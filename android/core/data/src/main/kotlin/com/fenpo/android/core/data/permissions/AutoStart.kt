package com.fenpo.android.core.data.permissions

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import java.util.Locale

/**
 * The auto-start switch some manufacturers add: without it their system ends Fenpo's connection
 * and does not let it start again, whatever Android's own battery setting says. No app can read the
 * switch, so Fenpo only shows the way to it, and only on those phones.
 */
object AutoStart {
    /** The brand to name in the text, or `null` on phones without such a switch. */
    val brand: String?
        get() = brandOf(Build.MANUFACTURER, Build.BRAND)

    internal fun brandOf(
        manufacturer: String,
        brand: String,
    ): String? {
        val names = listOf(brand, manufacturer).map { it.trim().lowercase(Locale.ROOT) }
        return names.firstNotNullOfOrNull { BRANDS[it] }
    }

    /** Opens the manufacturer's list, or Fenpo's own page in Android's settings where that is not found. */
    fun open(context: Context) {
        val appPage =
            Intent(
                Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                Uri.fromParts("package", context.packageName, null),
            )
        val pages = PAGES.map { (app, page) -> Intent().setComponent(ComponentName(app, page)) } + appPage
        // The names differ by version; the first page that exists and may be opened wins.
        pages.firstOrNull { page ->
            runCatching { context.startActivity(page.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }.isSuccess
        }
    }

    private val BRANDS =
        mapOf(
            "xiaomi" to "Xiaomi",
            "redmi" to "Redmi",
            "poco" to "POCO",
            "huawei" to "Huawei",
            "honor" to "Honor",
            "oppo" to "OPPO",
            "realme" to "realme",
            "oneplus" to "OnePlus",
            "vivo" to "vivo",
            "iqoo" to "iQOO",
        )

    private val PAGES =
        listOf(
            "com.miui.securitycenter" to "com.miui.permcenter.autostart.AutoStartManagementActivity",
            "com.huawei.systemmanager" to
                "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity",
            "com.hihonor.systemmanager" to
                "com.hihonor.systemmanager.startupmgr.ui.StartupNormalAppListActivity",
            "com.huawei.systemmanager" to "com.huawei.systemmanager.optimize.process.ProtectActivity",
            "com.coloros.safecenter" to "com.coloros.safecenter.startupapp.StartupAppListActivity",
            "com.coloros.safecenter" to "com.coloros.safecenter.permission.startup.StartupAppListActivity",
            "com.oppo.safe" to "com.oppo.safe.permission.startup.StartupAppListActivity",
            "com.oneplus.security" to "com.oneplus.security.chainlaunch.view.ChainLaunchAppListActivity",
            "com.vivo.permissionmanager" to "com.vivo.permissionmanager.activity.BgStartUpManagerActivity",
        )
}
