package kr.featherx.calendar.core

import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.security.MessageDigest
import java.security.SecureRandom
import java.time.Instant
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * 동기화 코드 하나로 '공간 이름'과 '암호 열쇠'를 따로 만듦 (PC와 같은 방식).
 * 서버에는 암호화된 내용만 올라감 (AES-256-GCM, 항목 아이디를 덧붙임 자료로 묶음)
 */
class SyncCrypto(code: String) {
    val code: String = normalize(code)
    val spaceId: String
    private val key: ByteArray

    init {
        require(isValid(this.code)) { "동기화 코드가 올바르지 않아요" }
        spaceId = MessageDigest.getInstance("SHA-256").digest(("featherx-calendar/space/v1/" + this.code).toByteArray(Charsets.UTF_8))
            .joinToString("") { "%02x".format(it) }
        key = hkdf(this.code.toByteArray(Charsets.UTF_8), "featherx-calendar".toByteArray(), "enc/v1".toByteArray(), 32)
    }

    fun encrypt(itemId: String, plainJson: String): String {
        val nonce = ByteArray(12).also { rng.nextBytes(it) }
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.ENCRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, nonce))
        c.updateAAD(itemId.toByteArray(Charsets.UTF_8))
        val ct = c.doFinal(plainJson.toByteArray(Charsets.UTF_8)) // 암호문 + 태그 16바이트
        val all = ByteArray(1 + 12 + ct.size)
        all[0] = 1
        System.arraycopy(nonce, 0, all, 1, 12)
        System.arraycopy(ct, 0, all, 13, ct.size)
        return Base64.getEncoder().encodeToString(all)
    }

    fun decrypt(itemId: String, data: String): String? = try {
        val all = Base64.getDecoder().decode(data)
        if (all.size < 29 || all[0].toInt() != 1) null
        else {
            val c = Cipher.getInstance("AES/GCM/NoPadding")
            c.init(Cipher.DECRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, all, 1, 12))
            c.updateAAD(itemId.toByteArray(Charsets.UTF_8))
            String(c.doFinal(all, 13, all.size - 13), Charsets.UTF_8)
        }
    } catch (e: Exception) { null }

    companion object {
        private const val ALPHABET = "0123456789ABCDEFGHJKMNPQRSTVWXYZ" // 크록퍼드 32진수 (I·L·O·U 없음)
        private val rng = SecureRandom()

        fun newCode(): String {
            val b = ByteArray(25).also { rng.nextBytes(it) }
            return format(String(CharArray(25) { ALPHABET[b[it].toInt() and 31] }))
        }

        fun normalize(code: String?): String = buildString {
            for (raw in (code ?: "").uppercase()) {
                val c = when (raw) { 'O' -> '0'; 'I', 'L' -> '1'; else -> raw }
                if (ALPHABET.indexOf(c) >= 0) append(c)
            }
        }

        fun isValid(normalized: String) = normalized.length == 25

        fun format(code: String): String = normalize(code).chunked(5).joinToString("-")

        private fun hkdf(ikm: ByteArray, salt: ByteArray, info: ByteArray, len: Int): ByteArray {
            val mac = Mac.getInstance("HmacSHA256")
            mac.init(SecretKeySpec(salt, "HmacSHA256"))
            val prk = mac.doFinal(ikm)
            mac.init(SecretKeySpec(prk, "HmacSHA256"))
            val out = ByteArray(len)
            var t = ByteArray(0)
            var pos = 0
            var n = 1
            while (pos < len) {
                mac.update(t); mac.update(info); mac.update(n.toByte())
                t = mac.doFinal()
                val k = minOf(t.size, len - pos)
                System.arraycopy(t, 0, out, pos, k)
                pos += k; n++
            }
            return out
        }
    }
}

data class RemoteDoc(val id: String, val data: String, val updateTime: String, val serverTime: Instant, val deleted: Boolean, val device: String)
data class PushDoc(val id: String, val data: String, val deleted: Boolean, val device: String, val preconditionUpdateTime: String?)
data class PushResult(val id: String, val ok: Boolean, val updateTime: String?, val conflict: Boolean, val error: String?)

class SyncException(message: String, val status: Int = 0) : IOException(message)

interface SyncRemote {
    fun pullSince(space: String, since: Instant?): List<RemoteDoc>
    fun push(space: String, docs: List<PushDoc>): List<PushResult>
    fun get(space: String, id: String): RemoteDoc?
}

/** Firebase 설정 (우리아이 앨범 프로젝트 안의 깃털 캘린더 공간 — PC와 같음) */
object FirebaseConfig {
    const val PROJECT_ID = "baby-album-b6447"
    const val API_KEY = "AIzaSyBFu9stwJ1X1SHqehWZX3whX0bcX7xYFVI"
}

/** 아주 작은 HTTP 도우미 (외부 라이브러리 없이) */
object Http {
    class Res(val code: Int, val body: String)

    fun send(method: String, url: String, body: String? = null, headers: Map<String, String> = emptyMap(), form: Boolean = false): Res {
        val c = URL(url).openConnection() as HttpURLConnection
        try {
            c.requestMethod = method
            c.connectTimeout = 15000
            c.readTimeout = 30000
            c.setRequestProperty("User-Agent", "FeatherCalendar-Android")
            headers.forEach { (k, v) -> c.setRequestProperty(k, v) }
            if (body != null) {
                c.doOutput = true
                c.setRequestProperty("Content-Type", if (form) "application/x-www-form-urlencoded" else "application/json; charset=utf-8")
                c.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
            }
            val code = c.responseCode
            val stream = if (code >= 400) c.errorStream else c.inputStream
            val text = stream?.use { it.readBytes().toString(Charsets.UTF_8) } ?: ""
            return Res(code, text)
        } finally {
            c.disconnect()
        }
    }

    fun enc(s: String): String = URLEncoder.encode(s, "UTF-8")
}

/** Firebase 익명 로그인 (기기마다 하나). 갱신 토큰은 밖에서 보관 */
class FirebaseAuth(refreshToken: String?, private val onRefreshToken: (String) -> Unit) {
    @Volatile var refreshToken: String? = refreshToken; private set
    private var idToken: String? = null
    private var expires: Instant = Instant.EPOCH

    @Synchronized
    fun idToken(): String {
        idToken?.let { if (Instant.now().isBefore(expires.minusSeconds(180))) return it }
        refreshToken?.let { rt ->
            val r = Http.send("POST", "https://securetoken.googleapis.com/v1/token?key=${FirebaseConfig.API_KEY}",
                "grant_type=refresh_token&refresh_token=${Http.enc(rt)}", form = true)
            if (r.code == 200) {
                val j = Json.obj(r.body)
                idToken = j.str("id_token")
                expires = Instant.now().plusSeconds((j.str("expires_in") ?: "3600").toLong())
                val nrt = j.str("refresh_token")
                if (nrt != null && nrt != refreshToken) { refreshToken = nrt; onRefreshToken(nrt) }
                return idToken!!
            }
            if (r.code != 400 && r.code != 401) throw SyncException("로그인 갱신 실패 (${r.code})", r.code)
            refreshToken = null
        }
        val r = Http.send("POST", "https://identitytoolkit.googleapis.com/v1/accounts:signUp?key=${FirebaseConfig.API_KEY}", "{\"returnSecureToken\":true}")
        if (r.code != 200) throw SyncException("동기화 서버 로그인 실패 (${r.code}) ${r.body.take(200)}", r.code)
        val j = Json.obj(r.body)
        idToken = j.str("idToken")
        refreshToken = j.str("refreshToken")
        expires = Instant.now().plusSeconds((j.str("expiresIn") ?: "3600").toLong())
        refreshToken?.let(onRefreshToken)
        return idToken!!
    }

    @Synchronized fun invalidate() { idToken = null }
}

/** Firestore REST. 경로: featherCalendar/{공간}/items/{항목} — PC와 같은 칸(d·u·dev·del) */
class FirestoreRemote(private val auth: FirebaseAuth) : SyncRemote {
    private val root = "projects/${FirebaseConfig.PROJECT_ID}/databases/(default)/documents"
    private val base = "https://firestore.googleapis.com/v1/$root"
    private fun docName(space: String, id: String) = "$root/featherCalendar/$space/items/$id"

    private fun call(method: String, url: String, body: String?, retried: Boolean = false): Http.Res {
        val r = Http.send(method, url, body, mapOf("Authorization" to "Bearer ${auth.idToken()}"))
        if (r.code == 401 && !retried) { auth.invalidate(); return call(method, url, body, true) }
        return r
    }

    override fun pullSince(space: String, since: Instant?): List<RemoteDoc> {
        val all = ArrayList<RemoteDoc>()
        val from = since ?: Instant.parse("2000-01-01T00:00:00Z")
        var startAt: Map<String, Any?>? = null
        while (true) {
            val sq = linkedMapOf<String, Any?>(
                "from" to listOf(mapOf("collectionId" to "items")),
                "where" to mapOf("fieldFilter" to mapOf(
                    "field" to mapOf("fieldPath" to "u"), "op" to "GREATER_THAN_OR_EQUAL",
                    "value" to mapOf("timestampValue" to rfc3339(from)))),
                "orderBy" to listOf(
                    mapOf("field" to mapOf("fieldPath" to "u"), "direction" to "ASCENDING"),
                    mapOf("field" to mapOf("fieldPath" to "__name__"), "direction" to "ASCENDING")),
                "limit" to PAGE,
            )
            if (startAt != null) sq["startAt"] = startAt
            val r = call("POST", "$base/featherCalendar/$space:runQuery", Json.write(mapOf("structuredQuery" to sq)))
            if (r.code != 200) throw SyncException("받아오기 실패 (${r.code}) ${r.body.take(200)}", r.code)
            val arr = Json.parse(r.body) as? List<*> ?: emptyList<Any?>()
            var got = 0
            var lastName: String? = null
            var lastU: String? = null
            for (row in arr) {
                @Suppress("UNCHECKED_CAST")
                val doc = (row as? Map<String, Any?>)?.map("document") ?: continue
                got++
                val rd = parseDoc(doc) ?: continue
                all.add(rd)
                lastName = doc.str("name")
                lastU = doc.map("fields")?.map("u")?.str("timestampValue")
            }
            if (got < PAGE || lastName == null || lastU == null) break
            startAt = mapOf("values" to listOf(mapOf("timestampValue" to lastU), mapOf("referenceValue" to lastName)), "before" to false)
        }
        return all
    }

    private fun parseDoc(doc: Map<String, Any?>): RemoteDoc? {
        val name = doc.str("name") ?: return null
        val f = doc.map("fields") ?: return null
        val id = name.substringAfterLast('/')
        val u = f.map("u")?.str("timestampValue")
        return RemoteDoc(
            id, f.map("d")?.str("stringValue") ?: "", doc.str("updateTime") ?: "",
            u?.let { Dates.utc(it) } ?: Instant.EPOCH, f.map("del")?.bool("booleanValue") ?: false, f.map("dev")?.str("stringValue") ?: "",
        )
    }

    override fun push(space: String, docs: List<PushDoc>): List<PushResult> {
        val results = ArrayList<PushResult>()
        for (chunk in docs.chunked(200)) {
            val writes = chunk.map { d ->
                linkedMapOf<String, Any?>(
                    "update" to mapOf("name" to docName(space, d.id), "fields" to mapOf(
                        "d" to mapOf("stringValue" to d.data), "dev" to mapOf("stringValue" to d.device), "del" to mapOf("booleanValue" to d.deleted))),
                    "updateTransforms" to listOf(mapOf("fieldPath" to "u", "setToServerValue" to "REQUEST_TIME")),
                    "currentDocument" to (if (d.preconditionUpdateTime != null) mapOf("updateTime" to d.preconditionUpdateTime) else mapOf("exists" to false)),
                )
            }
            val r = call("POST", "$base:batchWrite", Json.write(mapOf("writes" to writes)))
            if (r.code != 200) throw SyncException("올리기 실패 (${r.code}) ${r.body.take(200)}", r.code)
            val j = Json.obj(r.body)
            val wr = j.list("writeResults") ?: arrayListOf()
            val st = j.list("status") ?: arrayListOf()
            chunk.forEachIndexed { i, d ->
                @Suppress("UNCHECKED_CAST")
                val s = st.getOrNull(i) as? Map<String, Any?>
                val code = s?.int("code") ?: 0
                @Suppress("UNCHECKED_CAST")
                if (code == 0) results.add(PushResult(d.id, true, (wr.getOrNull(i) as? Map<String, Any?>)?.str("updateTime"), false, null))
                else results.add(PushResult(d.id, false, null, code == 5 || code == 6 || code == 9, s?.str("message") ?: "code $code"))
            }
        }
        return results
    }

    override fun get(space: String, id: String): RemoteDoc? {
        val r = call("GET", "$base/featherCalendar/$space/items/$id", null)
        if (r.code == 404) return null
        if (r.code != 200) throw SyncException("가져오기 실패 (${r.code})", r.code)
        return parseDoc(Json.obj(r.body))
    }

    companion object {
        private const val PAGE = 300
        fun rfc3339(i: Instant): String = i.toString().let { s ->
            // 마이크로초 6자리로 (PC와 같은 모양)
            val dot = s.indexOf('.')
            if (dot < 0) s.removeSuffix("Z") + ".000000Z" else s.substring(0, dot + 1) + s.substring(dot + 1, s.length - 1).padEnd(6, '0').take(6) + "Z"
        }
    }
}

class SyncReport {
    var pulled = 0
    var pushed = 0
    var unreadable = 0
    var failed = 0
    val conflicts = ArrayList<String>()
}

/**
 * 받아오기(서버 시각 기준 바뀐 것만) → 올리기(서버 버전 조건부 쓰기).
 * 같은 항목을 동시에 고치면 나중에 고친 쪽을 남기고 밀린 쪽은 변경 이력에 남김 (PC와 같은 규칙)
 */
class SyncEngine(private val store: DataStore, private val remote: SyncRemote, private val crypto: SyncCrypto) {
    val spaceId get() = crypto.spaceId
    private val running = java.util.concurrent.atomic.AtomicBoolean(false)

    fun syncOnce(): SyncReport? {
        if (!running.compareAndSet(false, true)) return null
        try {
            val report = SyncReport()
            pull(report)
            for (round in 0 until 3) if (!push(report)) break
            return report
        } finally {
            running.set(false)
        }
    }

    private fun open(doc: RemoteDoc, report: SyncReport): Item? {
        val json = crypto.decrypt(doc.id, doc.data) ?: run { report.unreadable++; return null }
        val item = Items.fromJson(json)
        if (item == null || item.id != doc.id) { report.unreadable++; return null }
        return item
    }

    private fun note(r: ApplyResult, item: Item, report: SyncReport) {
        if (r == ApplyResult.RemoteWonConflict || r == ApplyResult.LocalWonConflict) report.conflicts.add("${item.kindLabel} '${item.displayTitle}'")
    }

    private fun pull(report: SyncReport) {
        val cursor = store.syncCursor
        val docs = remote.pullSince(crypto.spaceId, cursor?.minusSeconds(5))
        var max = cursor ?: Instant.EPOCH
        for (doc in docs) {
            if (doc.serverTime.isAfter(max)) max = doc.serverTime
            val item = open(doc, report) ?: continue
            val r = store.applyRemote(item, doc.updateTime)
            if (r == ApplyResult.Applied || r == ApplyResult.RemoteWonConflict) report.pulled++
            note(r, item, report)
        }
        if (max.isAfter(cursor ?: Instant.EPOCH)) store.setCursor(max)
    }

    private fun push(report: SyncReport): Boolean {
        val dirty = store.dirtyItems()
        if (dirty.isEmpty()) return false
        val docs = dirty.map { PushDoc(it.item.id, crypto.encrypt(it.item.id, it.item.toJson()), it.item.deleted, store.deviceId, it.remoteUpdateTime) }
        val results = remote.push(crypto.spaceId, docs)
        var again = false
        val revs = dirty.associate { it.item.id to it.rev }
        for (res in results) {
            if (res.ok && res.updateTime != null) {
                store.markPushed(res.id, revs.getValue(res.id), res.updateTime)
                report.pushed++
            } else if (res.conflict) {
                val rd = remote.get(crypto.spaceId, res.id)
                if (rd == null) { store.forgetRemote(res.id); again = true; continue }
                val item = open(rd, report)
                if (item == null) { store.forceRemoteTime(res.id, rd.updateTime); again = true; continue }
                val r = store.applyRemote(item, rd.updateTime)
                note(r, item, report)
                if (r == ApplyResult.LocalWonConflict) again = true
            } else report.failed++
        }
        return again
    }
}
