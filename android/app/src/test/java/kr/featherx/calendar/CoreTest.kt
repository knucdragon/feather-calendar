package kr.featherx.calendar

import kr.featherx.calendar.core.*
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.nio.file.Files
import java.time.DayOfWeek
import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime

/** 핵심 규칙 시험 (PC판 시험과 같은 기대값) */
class CoreTest {
    private fun d(y: Int, m: Int, dd: Int) = LocalDate.of(y, m, dd)

    @Test fun lunar() {
        val l = Lunar.toLunar(d(2025, 10, 6))
        assertEquals(8, l.month); assertEquals(15, l.day)
        assertEquals(d(2026, 9, 25), Lunar.toSolar(2026, 8, 15))
        assertTrue(Lunar.toLunar(d(2023, 3, 22)).leap)
    }

    @Test fun holidays() {
        assertEquals("대체공휴일", KoreanHolidays.nameOf(d(2025, 5, 6)))
        assertEquals("노동절", KoreanHolidays.nameOf(d(2026, 5, 1)))
        assertEquals(22, WorkCalendar.workdaysInMonth(2025, 12))
        assertEquals(d(2027, 2, 9).let { KoreanHolidays.isHoliday(it) }, true)
    }

    @Test fun recurrence() {
        val w = Recurrence().also { it.kind = RepeatKind.Weekly; it.days = listOf(DayOfWeek.MONDAY, DayOfWeek.WEDNESDAY) }
        assertEquals(4, w.occurrences(d(2026, 12, 7), d(2026, 12, 1), d(2026, 12, 20)).size)
        assertEquals("매주 월·수요일", w.describe(d(2026, 12, 7)))
        val kept = RecurrencePresets.build("weekly", d(2026, 12, 7), w, d(2026, 12, 7), null)!!
        assertEquals(2, kept.days!!.size)
    }

    @Test fun parser() {
        val t = d(2026, 12, 7)
        val q = QuickParser.parse("다음주 화요일 10시~12시 투자심의위원회", t)
        assertEquals(d(2026, 12, 15), q.date); assertEquals(LocalTime.of(10, 0), q.start); assertEquals("투자심의위원회", q.title)
        val q2 = QuickParser.parse("매월 31일 정산", d(2026, 11, 7))
        assertEquals(d(2026, 12, 31), q2.date); assertEquals(31, q2.recurrence!!.monthDay)
        assertEquals(QuickKind.Todo, QuickParser.parse("우유 사기", t).kind)
    }

    @Test fun markup() {
        val s = "[ ] 할 일 {h:yellow}형광펜{/h} {b}굵게{/b}\n[x] 끝낸 일"
        assertEquals(s, Markup.serialize(Markup.parse(s)))
        assertEquals("☐ 할 일 형광펜 굵게\n☑ 끝낸 일", Markup.toPlain(s))
    }

    @Test fun crypto() {
        val c = SyncCrypto("ABCDE-FGHJK-MNPQR-STVWX-YZ012")
        assertEquals("366a720255e9aaccd2afae62a91dea1c49088a1051251e501f644d325fa711c0", c.spaceId)
        val enc = c.encrypt("id-1", "{\"a\":\"한글\"}")
        assertEquals("{\"a\":\"한글\"}", c.decrypt("id-1", enc))
        assertNull(c.decrypt("id-2", enc))
    }

    @Test fun json() {
        val e = EventItem().apply { title = "회의 \"따옴표\" 😀"; categoryId = "cat-work"; reminders = listOf(30, 10) }
        val back = Items.fromJson(e.toJson()) as EventItem
        assertEquals(e.title, back.title); assertEquals(listOf(30, 10), back.reminders)
        assertTrue(e.sameContent(back))
    }

    /** 가짜 서버로 두 기기 동기화 (동시에 고치면 나중 것이 남고 밀린 것은 이력에) */
    @Test fun syncTwoDevices() {
        val server = FakeRemote()
        val code = SyncCrypto.newCode()
        val a = DataStore(tmp(), "a"); a.load()
        val b = DataStore(tmp(), "b"); b.load()
        val ea = SyncEngine(a, server, SyncCrypto(code))
        val eb = SyncEngine(b, server, SyncCrypto(code))
        val t = TodoItem().apply { title = "보고서"; date = d(2026, 12, 8) }
        a.save(t)
        ea.syncOnce(); eb.syncOnce()
        assertNotNull(b.get<TodoItem>(t.id))
        // 동시에 고침
        a.save(a.get<TodoItem>(t.id)!!.copyAs<TodoItem>().also { it.title = "보고서 A" })
        Thread.sleep(5)
        b.save(b.get<TodoItem>(t.id)!!.copyAs<TodoItem>().also { it.title = "보고서 B" })
        ea.syncOnce(); eb.syncOnce(); ea.syncOnce()
        assertEquals("보고서 B", a.get<TodoItem>(t.id)!!.title)
        assertEquals("보고서 B", b.get<TodoItem>(t.id)!!.title)
        assertTrue(a.historyOf(t.id).any { it.reason == "conflict" })
        a.flush(); b.flush()
    }

    private fun tmp(): File = Files.createTempDirectory("fc").toFile()

    class FakeRemote : SyncRemote {
        private val docs = HashMap<String, RemoteDoc>()
        private var clock = 1_700_000_000_000L
        private fun now() = Instant.ofEpochMilli(++clock)
        override fun pullSince(space: String, since: Instant?): List<RemoteDoc> =
            docs.values.filter { since == null || !it.serverTime.isBefore(since) }.sortedBy { it.serverTime }
        override fun push(space: String, docs: List<PushDoc>): List<PushResult> = docs.map { d ->
            val cur = this.docs[d.id]
            val ok = if (d.preconditionUpdateTime == null) cur == null else cur != null && cur.updateTime == d.preconditionUpdateTime
            if (!ok) PushResult(d.id, false, null, true, "precondition")
            else { val n = now(); this.docs[d.id] = RemoteDoc(d.id, d.data, n.toString(), n, d.deleted, d.device); PushResult(d.id, true, n.toString(), false, null) }
        }
        override fun get(space: String, id: String) = docs[id]
    }
}
