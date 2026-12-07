package kr.featherx.calendar

import android.app.Application
import kr.featherx.calendar.data.Repo

class FeatherApp : Application() {
    override fun onCreate() {
        super.onCreate()
        Repo.init(this)
    }
}
