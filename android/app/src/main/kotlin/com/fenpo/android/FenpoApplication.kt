package com.fenpo.android

import android.app.Application
import com.fenpo.android.core.connection.ConnectionStarter
import com.fenpo.android.core.connection.DiagnosticReport
import com.fenpo.android.core.connection.host.PhoneHostStarter
import com.fenpo.android.feature.home.widget.PcWidgetUpdater
import dagger.hilt.android.HiltAndroidApp
import javax.inject.Inject

/** Application entry point; sets up Hilt, connects to the paired PC whenever Fenpo is opened and keeps the widget current. */
@HiltAndroidApp
class FenpoApplication : Application() {
    @Inject lateinit var connectionStarter: ConnectionStarter

    @Inject lateinit var phoneHostStarter: PhoneHostStarter

    @Inject lateinit var widgets: PcWidgetUpdater

    @Inject lateinit var diagnosticReport: DiagnosticReport

    override fun onCreate() {
        super.onCreate()
        diagnosticReport.watch()
        connectionStarter.watch(this)
        phoneHostStarter.watch(this)
        widgets.watch()
    }
}
