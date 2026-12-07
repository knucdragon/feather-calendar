package kr.featherx.calendar.work

import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.ComponentName
import android.content.Context
import android.provider.CalendarContract
import kr.featherx.calendar.core.FirebaseAuth
import kr.featherx.calendar.core.FirestoreRemote
import kr.featherx.calendar.core.SyncCrypto
import kr.featherx.calendar.core.SyncEngine
import kr.featherx.calendar.core.SyncReport
import kr.featherx.calendar.data.Repo
import kr.featherx.calendar.data.Secrets
import kr.featherx.calendar.widget.Widgets
import java.time.Instant

/**
 * 뒤에서 하는 일 (안드로이드 기본 작업 예약 — 따로 라이브러리 없이 가볍게)
 * - 동기화: 30분마다 + 고친 뒤 몇 초 뒤 (인터넷이 있을 때만)
 * - 폰 캘린더가 바뀌면 위젯·알림 새로 고침
 */
class FeatherJobs : JobService() {
    override fun onStartJob(params: JobParameters): Boolean {
        Repo.init(applicationContext)
        Repo.io.execute {
            try {
                when (params.jobId) {
                    JOB_SYNC, JOB_SYNC_SOON -> SyncRunner.run()
                    JOB_CAL -> {
                        Repo.refreshAll()
                        watchCalendar(applicationContext)
                    }
                }
            } catch (_: Exception) {
            } finally {
                jobFinished(params, false)
            }
        }
        return true
    }

    override fun onStopJob(params: JobParameters): Boolean = params.jobId != JOB_CAL

    companion object {
        const val JOB_SYNC = 1
        const val JOB_SYNC_SOON = 2
        const val JOB_CAL = 3

        private fun js(ctx: Context) = ctx.getSystemService(JobScheduler::class.java)
        private fun cn(ctx: Context) = ComponentName(ctx, FeatherJobs::class.java)

        /** 앱·폰이 켜질 때마다 불러도 됨 (이미 있으면 그대로) */
        fun ensure(ctx: Context) {
            val s = Repo.settings
            if (s.syncEnabled) {
                if (js(ctx).getPendingJob(JOB_SYNC) == null) js(ctx).schedule(
                    JobInfo.Builder(JOB_SYNC, cn(ctx)).setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                        .setPeriodic(30 * 60 * 1000L, 10 * 60 * 1000L).setPersisted(true).build(),
                )
            } else js(ctx).cancel(JOB_SYNC)
            watchCalendar(ctx)
        }

        fun syncSoon(ctx: Context, delayMs: Long = 3000) {
            if (!Repo.settings.syncEnabled) return
            js(ctx).schedule(
                JobInfo.Builder(JOB_SYNC_SOON, cn(ctx)).setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                    .setMinimumLatency(delayMs).setOverrideDeadline(delayMs + 60_000).build(),
            )
        }

        /** 폰 캘린더가 바뀌면 깨워 달라고 (한 번 울리면 다시 걸어 둠) */
        fun watchCalendar(ctx: Context) {
            if (!Repo.phone.hasRead()) return
            runCatching {
                js(ctx).schedule(
                    JobInfo.Builder(JOB_CAL, cn(ctx))
                        .addTriggerContentUri(JobInfo.TriggerContentUri(CalendarContract.Events.CONTENT_URI, JobInfo.TriggerContentUri.FLAG_NOTIFY_FOR_DESCENDANTS))
                        .setTriggerContentUpdateDelay(1500).setTriggerContentMaxDelay(20_000).build(),
                )
            }
        }
    }
}

/** 자체 동기화 실행 (PC와 같은 공간·암호) */
object SyncRunner {
    private var auth: FirebaseAuth? = null

    @Synchronized
    fun run(): SyncReport? {
        val s = Repo.settings
        if (!s.syncEnabled) return null
        val code = Secrets.unprotect(s.syncCodeProtected) ?: run { s.lastSyncError = "동기화 코드를 읽지 못했어요. 다시 넣어 주세요"; Repo.saveSettings(); return null }
        return try {
            val a = auth ?: FirebaseAuth(Secrets.unprotect(s.syncAuthProtected)) { rt ->
                s.syncAuthProtected = Secrets.protect(rt)
                Repo.saveSettings()
            }.also { auth = it }
            val report = SyncEngine(Repo.store, FirestoreRemote(a), SyncCrypto(code)).syncOnce()
            Repo.store.flush()
            if (report != null) {
                s.lastSyncUtc = Instant.now()
                s.lastSyncError = if (report.failed > 0) "올리지 못한 항목 ${report.failed}개 (다음에 다시 시도)" else null
                Repo.saveSettings()
                if (report.pulled > 0) Repo.onDataChanged(false)
                if (report.conflicts.isNotEmpty()) Notifier.conflicts(Repo.app, report.conflicts)
            }
            report
        } catch (e: Exception) {
            s.lastSyncError = if (e is java.net.UnknownHostException || e is java.net.SocketTimeoutException) "인터넷 연결을 확인해 주세요" else (e.message ?: "동기화 문제")
            Repo.saveSettings()
            null
        }
    }

    /** 새 공간 만들기 (첫 기기) — 코드 돌려줌 */
    fun create(): String {
        val code = SyncCrypto.newCode()
        enable(code)
        return code
    }

    fun join(code: String) {
        val n = SyncCrypto.normalize(code)
        require(SyncCrypto.isValid(n)) { "동기화 코드는 25자예요. 다시 확인해 주세요" }
        enable(SyncCrypto.format(n))
    }

    private fun enable(code: String) {
        val s = Repo.settings
        s.syncCodeProtected = Secrets.protect(code)
        s.syncEnabled = true
        s.lastSyncUtc = null
        s.lastSyncError = null
        Repo.saveSettings()
        Repo.store.resetSyncState()
        FeatherJobs.ensure(Repo.app)
        FeatherJobs.syncSoon(Repo.app, 300)
    }

    fun disable() {
        val s = Repo.settings
        s.syncEnabled = false
        Repo.saveSettings()
        FeatherJobs.ensure(Repo.app)
    }

    fun code(): String? = Secrets.unprotect(Repo.settings.syncCodeProtected)
}

/** 위젯 갱신도 함께 하는 짧은 도우미 */
internal fun refreshWidgets(ctx: Context) = Widgets.updateAll(ctx)
