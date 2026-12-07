package kr.featherx.calendar.core

import java.io.File
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit

/** 원자적 파일 쓰기 — 임시 파일에 쓰고 바꿔 끼움 (이전 파일은 .bak) */
object SafeFile {
    fun write(f: File, text: String) {
        f.parentFile?.mkdirs()
        val tmp = File(f.path + ".tmp")
        tmp.outputStream().use { o -> o.write(text.toByteArray(Charsets.UTF_8)); o.fd.sync() }
        if (f.exists()) runCatching { Files.copy(f.toPath(), File(f.path + ".bak").toPath(), StandardCopyOption.REPLACE_EXISTING) }
        try {
            Files.move(tmp.toPath(), f.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE)
        } catch (e: Exception) {
            Files.move(tmp.toPath(), f.toPath(), StandardCopyOption.REPLACE_EXISTING)
        }
    }

    /** 읽기 — 본 파일이 깨졌으면 .bak으로 */
    fun <T> read(f: File, parse: (String) -> T?): T? {
        for (p in listOf(f, File(f.path + ".bak"))) {
            try {
                if (!p.exists()) continue
                val t = p.readText(Charsets.UTF_8)
                if (t.isBlank()) continue
                parse(t)?.let { return it }
            } catch (_: Exception) { }
        }
        return null
    }
}

class ItemMeta(var dirty: Boolean = false, var localRev: Long = 0, var remoteUpdateTime: String? = null)

class HistoryEntry(val itemId: String, val atUtc: Instant, val reason: String, val json: String, val summary: String) {
    fun toItem(): Item? = Items.fromJson(json)
    val reasonLabel: String
        get() = when (reason) {
            "edit" -> "고치기 전"; "delete" -> "지우기 전"; "restore" -> "되살리기 전"
            "remote" -> "다른 기기에서 바뀌기 전"; "conflict" -> "동시에 고쳐서 밀린 내용"; "undo" -> "되돌리기 전"
            else -> reason
        }

    fun toMap(): Map<String, Any?> = linkedMapOf("itemId" to itemId, "atUtc" to Dates.utcText(atUtc), "reason" to reason, "json" to json, "summary" to summary)

    companion object {
        fun from(m: Map<String, Any?>): HistoryEntry? {
            val id = m.str("itemId") ?: return null
            return HistoryEntry(id, Dates.utc(m.str("atUtc")) ?: return null, m.str("reason") ?: "", m.str("json") ?: return null, m.str("summary") ?: "")
        }
    }
}

enum class ChangeSource { Local, Remote, Undo }
enum class ApplyResult { Unchanged, Applied, Adopted, RemoteWonConflict, LocalWonConflict }

class DirtyItem(val item: Item, val rev: Long, val remoteUpdateTime: String?)

/**
 * 깃털 캘린더 자료 보관소 (PC와 같은 파일 모양: items.json·sync-meta.json·history.jsonl).
 * 파일 손실이 없도록 임시 파일에 쓴 뒤 바꿔 끼우고(.bak), 하루 한 번 백업(14개), 지운 항목은 휴지통(30일),
 * 고칠 때마다 이전 내용은 변경 이력에 남김
 */
class DataStore(val dir: File, val deviceId: String, private val clock: () -> Instant = { Instant.now() }) {
    private val gate = Any()
    private val items = HashMap<String, Item>()
    private val meta = HashMap<String, ItemMeta>()
    private val history = ArrayList<HistoryEntry>()
    private val pendingHistory = ArrayList<HistoryEntry>()
    private val undo = ArrayList<Pair<String, String?>>()
    private var pendingItems = false
    private var pendingMeta = false
    private val saver = Executors.newSingleThreadScheduledExecutor { r -> Thread(r, "feather-store").apply { isDaemon = true } }
    private var saveTask: ScheduledFuture<*>? = null
    private val listeners = java.util.concurrent.CopyOnWriteArrayList<(List<String>, ChangeSource) -> Unit>()

    @Volatile var syncCursor: Instant? = null; private set

    private val itemsFile get() = File(dir, "items.json")
    private val metaFile get() = File(dir, "sync-meta.json")
    private val historyFile get() = File(dir, "history.jsonl")
    val backupDir get() = File(dir, "backups")

    init { dir.mkdirs() }

    fun onChanged(l: (List<String>, ChangeSource) -> Unit) { listeners.add(l) }
    fun removeListener(l: (List<String>, ChangeSource) -> Unit) { listeners.remove(l) }
    private fun raise(ids: List<String>, src: ChangeSource) { if (ids.isNotEmpty()) listeners.forEach { runCatching { it(ids, src) } } }

    // ───────────── 읽기·쓰기 ─────────────

    fun load() {
        synchronized(gate) {
            items.clear(); meta.clear(); history.clear()
            val list = SafeFile.read(itemsFile) { parseItems(it) } ?: latestBackup() ?: emptyList()
            for (it in list) items[it.id] = it
            SafeFile.read(metaFile) { Json.obj(it) }?.let { mf ->
                syncCursor = Dates.utc(mf.str("cursor"))
                mf.map("items")?.forEach { (k, v) ->
                    @Suppress("UNCHECKED_CAST")
                    val mm = v as? Map<String, Any?> ?: return@forEach
                    if (items.containsKey(k)) meta[k] = ItemMeta(mm.bool("dirty"), (mm["localRev"] as? Number)?.toLong() ?: 0, mm.str("remoteUpdateTime"))
                }
            }
            loadHistory()
        }
    }

    private fun parseItems(text: String): List<Item>? = runCatching {
        @Suppress("UNCHECKED_CAST")
        Json.arr(text).mapNotNull { (it as? MutableMap<String, Any?>)?.let(Items::fromMap) }
    }.getOrNull()

    private fun latestBackup(): List<Item>? {
        val files = backupDir.listFiles { f -> f.name.startsWith("items-") && f.name.endsWith(".json") }?.sortedByDescending { it.name } ?: return null
        for (f in files) parseItems(runCatching { f.readText() }.getOrDefault(""))?.let { return it }
        return null
    }

    private fun loadHistory() {
        if (!historyFile.exists()) return
        val cutoff = clock().minusSeconds(HISTORY_DAYS * 86400L)
        var lines = 0
        runCatching {
            historyFile.forEachLine(Charsets.UTF_8) { line ->
                lines++
                if (line.isBlank()) return@forEachLine
                runCatching { HistoryEntry.from(Json.obj(line)) }.getOrNull()?.let { if (!it.atUtc.isBefore(cutoff)) history.add(it) }
            }
        }
        trimHistory()
        if (lines > history.size + 500) SafeFile.write(historyFile, history.joinToString("") { Json.write(it.toMap()) + "\n" })
    }

    private fun trimHistory() {
        for ((_, g) in history.groupBy { it.itemId }) {
            if (g.size > HISTORY_PER_ITEM) g.sortedByDescending { it.atUtc }.drop(HISTORY_PER_ITEM).forEach { history.remove(it) }
        }
    }

    private fun scheduleSave() {
        synchronized(gate) {
            saveTask?.cancel(false)
            saveTask = saver.schedule({ flush() }, 300, TimeUnit.MILLISECONDS)
        }
    }

    /** 미뤄 둔 저장을 바로 함 (앱이 뒤로 갈 때·위젯 작업 끝에 부름) */
    fun flush() {
        synchronized(gate) {
            if (pendingItems) {
                SafeFile.write(itemsFile, Json.write(items.values.sortedBy { it.id }.map { itemMap(it) }))
                pendingItems = false
            }
            if (pendingMeta) {
                val mm = LinkedHashMap<String, Any?>()
                for ((k, v) in meta) mm[k] = linkedMapOf("dirty" to v.dirty, "localRev" to v.localRev, "remoteUpdateTime" to v.remoteUpdateTime)
                SafeFile.write(metaFile, Json.write(linkedMapOf("cursor" to syncCursor?.let(Dates::utcText), "items" to mm)))
                pendingMeta = false
            }
            if (pendingHistory.isNotEmpty()) {
                historyFile.appendText(pendingHistory.joinToString("") { Json.write(it.toMap()) + "\n" }, Charsets.UTF_8)
                pendingHistory.clear()
            }
        }
    }

    private fun itemMap(it: Item): Map<String, Any?> = LinkedHashMap<String, Any?>().also { m -> m["kind"] = it.kind; m.putAll(it.m); m["kind"] = it.kind }

    /** 하루 한 번 백업 (14개 보관) */
    fun dailyBackup(today: LocalDate = LocalDate.now()) {
        runCatching {
            flush()
            backupDir.mkdirs()
            val target = File(backupDir, "items-%04d%02d%02d.json".format(today.year, today.monthValue, today.dayOfMonth))
            if (!target.exists() && itemsFile.exists()) itemsFile.copyTo(target)
            backupDir.listFiles { f -> f.name.startsWith("items-") }?.sortedByDescending { it.name }?.drop(14)?.forEach { it.delete() }
        }
    }

    // ───────────── 조회 ─────────────

    fun getAny(id: String): Item? = synchronized(gate) { items[id] }

    inline fun <reified T : Item> get(id: String): T? = (getAny(id) as? T)?.takeIf { !it.deleted }

    inline fun <reified T : Item> live(): List<T> = all().filterIsInstance<T>()

    fun all(includeDeleted: Boolean = false): List<Item> = synchronized(gate) { items.values.filter { includeDeleted || !it.deleted } }

    val count: Int get() = synchronized(gate) { items.size }

    // ───────────── 이 기기에서 고치기 ─────────────

    private fun metaOf(id: String) = meta.getOrPut(id) { ItemMeta() }

    private fun addHistory(prev: Item, reason: String) {
        val e = HistoryEntry(prev.id, clock(), reason, prev.toJson(), "${prev.kindLabel} · ${prev.displayTitle}")
        history.add(e)
        pendingHistory.add(e)
        val mine = history.filter { it.itemId == prev.id }
        if (mine.size > HISTORY_PER_ITEM) mine.sortedBy { it.atUtc }.take(mine.size - HISTORY_PER_ITEM).forEach { history.remove(it) }
    }

    /** 항목 저장 (새로 만들거나 고침). 넘긴 객체는 복사해서 보관 */
    fun save(item: Item, source: ChangeSource = ChangeSource.Local) {
        val copy = item.copy()
        synchronized(gate) {
            val prev = items[copy.id]
            if (prev != null && !prev.deleted && prev.sameContent(copy)) return
            if (prev != null) addHistory(prev, if (source == ChangeSource.Undo) "undo" else "edit")
            if (source != ChangeSource.Undo) {
                undo.add(copy.id to prev?.toJson())
                if (undo.size > 100) undo.removeAt(0)
            }
            copy.modifiedUtc = clock()
            copy.modifiedBy = deviceId
            items[copy.id] = copy
            val m = metaOf(copy.id)
            m.dirty = true; m.localRev++
            pendingItems = true; pendingMeta = true
        }
        scheduleSave()
        raise(listOf(copy.id), source)
    }

    /** 휴지통으로 (동기화로 다른 기기에서도 지워짐) */
    fun delete(id: String) {
        synchronized(gate) {
            val prev = items[id] ?: return
            if (prev.deleted) return
            val del = prev.copy()
            del.deleted = true
            del.deletedUtc = clock()
            addHistory(prev, "delete")
            undo.add(id to prev.toJson())
            if (undo.size > 100) undo.removeAt(0)
            del.modifiedUtc = clock()
            del.modifiedBy = deviceId
            items[id] = del
            val m = metaOf(id)
            m.dirty = true; m.localRev++
            pendingItems = true; pendingMeta = true
        }
        scheduleSave()
        raise(listOf(id), ChangeSource.Local)
    }

    fun restore(id: String): Boolean {
        val cur = getAny(id) ?: return false
        if (!cur.deleted) return false
        val r = cur.copy()
        r.deleted = false
        r.deletedUtc = null
        save(r)
        return true
    }

    val canUndo: Boolean get() = synchronized(gate) { undo.isNotEmpty() }

    /** 마지막으로 한 일을 되돌림. 설명을 돌려줌 */
    fun undo(): String? {
        val last = synchronized(gate) { undo.removeLastOrNull() } ?: return null
        val prevJson = last.second
        if (prevJson == null) {
            val cur = getAny(last.first) ?: return null
            val del = cur.copy()
            del.deleted = true
            del.deletedUtc = clock()
            save(del, ChangeSource.Undo)
            return "${cur.kindLabel} 만들기를 되돌렸어요"
        }
        val prev = Items.fromJson(prevJson) ?: return null
        save(prev, ChangeSource.Undo)
        return "${prev.kindLabel} '${prev.displayTitle}' 되돌렸어요"
    }

    // ───────────── 이력·휴지통 ─────────────

    fun historyOf(id: String): List<HistoryEntry> = synchronized(gate) { history.filter { it.itemId == id }.sortedByDescending { it.atUtc } }
    fun recentHistory(n: Int = 200): List<HistoryEntry> = synchronized(gate) { history.sortedByDescending { it.atUtc }.take(n) }

    fun restoreVersion(e: HistoryEntry): Boolean {
        val item = e.toItem() ?: return false
        item.deleted = false
        item.deletedUtc = null
        save(item)
        return true
    }

    fun trash(): List<Item> {
        val cutoff = clock().minusSeconds(TRASH_DAYS * 86400L)
        return synchronized(gate) {
            items.values.filter { it.deleted && !(it.deletedUtc ?: it.modifiedUtc).isBefore(cutoff) && it !is HighlightItem }
                .sortedByDescending { it.deletedUtc }
        }
    }

    fun compact() {
        val cutoff = clock().minusSeconds(180 * 86400L)
        synchronized(gate) {
            for (id in items.values.filter { it.deleted && (it.deletedUtc ?: it.modifiedUtc).isBefore(cutoff) }.map { it.id }) {
                if (meta[id]?.dirty == true) continue
                items.remove(id); meta.remove(id)
                pendingItems = true; pendingMeta = true
            }
        }
        scheduleSave()
    }

    fun ensureDefaults() {
        for (c in CategoryItem.defaults()) if (getAny(c.id) == null) save(c)
        synchronized(gate) { undo.clear() }
    }

    // ───────────── 동기화용 ─────────────

    fun dirtyItems(): List<DirtyItem> = synchronized(gate) {
        meta.filter { it.value.dirty && items.containsKey(it.key) }.map { DirtyItem(items[it.key]!!.copy(), it.value.localRev, it.value.remoteUpdateTime) }
    }

    val dirtyCount: Int get() = synchronized(gate) { meta.count { it.value.dirty } }

    fun markPushed(id: String, rev: Long, updateTime: String) {
        synchronized(gate) {
            val m = metaOf(id)
            m.remoteUpdateTime = updateTime
            if (m.localRev == rev) m.dirty = false
            pendingMeta = true
        }
        scheduleSave()
    }

    fun forgetRemote(id: String) {
        synchronized(gate) { val m = metaOf(id); m.remoteUpdateTime = null; m.dirty = true; pendingMeta = true }
        scheduleSave()
    }

    fun forceRemoteTime(id: String, updateTime: String) {
        synchronized(gate) { val m = metaOf(id); m.remoteUpdateTime = updateTime; m.dirty = true; pendingMeta = true }
        scheduleSave()
    }

    fun setCursor(c: Instant) {
        synchronized(gate) { syncCursor = c; pendingMeta = true }
        scheduleSave()
    }

    /** 새 동기화 공간에 들어갈 때 — 모든 항목을 올릴 것으로 표시 */
    fun resetSyncState() {
        synchronized(gate) {
            syncCursor = null
            for (id in items.keys) { val m = metaOf(id); m.dirty = true; m.remoteUpdateTime = null; m.localRev++ }
            pendingMeta = true
        }
        scheduleSave()
    }

    /** 다른 기기에서 온 내용 반영 (동시에 고쳤으면 나중에 고친 쪽, 밀린 쪽은 이력에) */
    fun applyRemote(remote: Item, updateTime: String): ApplyResult {
        val result: ApplyResult
        synchronized(gate) {
            val local = items[remote.id]
            val m = metaOf(remote.id)
            if (local != null && m.dirty) {
                result = if (local.sameContent(remote)) {
                    m.dirty = false; m.remoteUpdateTime = updateTime
                    ApplyResult.Adopted
                } else if (remote.modifiedUtc.isAfter(local.modifiedUtc)) {
                    addHistory(local, "conflict")
                    items[remote.id] = remote
                    m.dirty = false; m.remoteUpdateTime = updateTime; m.localRev++
                    ApplyResult.RemoteWonConflict
                } else {
                    addHistory(remote, "conflict")
                    m.remoteUpdateTime = updateTime
                    ApplyResult.LocalWonConflict
                }
            } else {
                if (local != null && m.remoteUpdateTime == updateTime) return ApplyResult.Unchanged
                result = if (local != null && local.sameContent(remote)) {
                    m.remoteUpdateTime = updateTime
                    ApplyResult.Unchanged
                } else {
                    if (local != null && !local.deleted) addHistory(local, "remote")
                    items[remote.id] = remote
                    m.remoteUpdateTime = updateTime
                    m.dirty = false
                    ApplyResult.Applied
                }
            }
            pendingItems = true; pendingMeta = true
        }
        scheduleSave()
        if (result == ApplyResult.Applied || result == ApplyResult.RemoteWonConflict) raise(listOf(remote.id), ChangeSource.Remote)
        return result
    }

    companion object {
        const val TRASH_DAYS = 30
        const val HISTORY_PER_ITEM = 30
        const val HISTORY_DAYS = 120
        fun todayDate(): LocalDate = LocalDate.now(ZoneId.systemDefault())
    }
}
