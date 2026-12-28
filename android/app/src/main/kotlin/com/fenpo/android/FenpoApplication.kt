package com.fenpo.android

import android.app.Application
import com.fenpo.android.core.connection.ConnectionStarter
import dagger.hilt.android.HiltAndroidApp
import javax.inject.Inject

/** Application entry point; sets up Hilt and connects to the paired PC whenever Fenpo is opened. */
@HiltAndroidApp
class FenpoApplication : Application() {
    @Inject lateinit var connectionStarter: ConnectionStarter

    override fun onCreate() {
        super.onCreate()
        connectionStarter.watch(this)
    }
}
