package com.fenpo.android.core.data.notifications

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.core.stringSetPreferencesKey
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import org.json.JSONObject
import java.time.LocalTime
import javax.inject.Inject
import javax.inject.Singleton

/**
 * An app that posted a notification on this phone, as listed in Settings > "Bildirim gönderen
 * uygulamalar".
 *
 * @property replyable One of its notifications had a reply box, so it can be answered from the PC.
 * @property hideText The PC learns only that the app has something new.
 * @property duringQuietHours It pops up on the PC in quiet hours too.
 */
data class NotificationApp(
    val appId: String,
    val name: String,
    val replyable: Boolean,
    val enabled: Boolean,
    val hideText: Boolean = false,
    val duringQuietHours: Boolean = false,
)

/**
 * The time in which notifications reach the PC without popping up there. Off until the user turns it on.
 *
 * @property from Minutes after midnight, as is [to]; past midnight when [to] is not later.
 */
data class QuietHours(
    val enabled: Boolean = false,
    val from: Int = 23 * 60,
    val to: Int = 7 * 60,
) {
    fun contains(time: LocalTime): Boolean {
        val minute = time.hour * 60 + time.minute
        return when {
            !enabled -> false
            from < to -> minute in from until to
            else -> minute >= from || minute < to
        }
    }
}

/**
 * Which apps' notifications go to the PC, and how.
 *
 * @property mirrorNewApps Apps seen for the first time are on (design: "Yeni uygulamalar da gönderilsin").
 * @property apps Apps seen so far, by name.
 */
data class NotificationAppSettings(
    val mirrorNewApps: Boolean = true,
    val apps: List<NotificationApp> = emptyList(),
    val quietHours: QuietHours = QuietHours(),
    private val included: Set<String> = emptySet(),
    private val excluded: Set<String> = emptySet(),
    private val hidden: Set<String> = emptySet(),
    private val loud: Set<String> = emptySet(),
) {
    /** Whether [appId]'s notifications go to the PC. */
    fun isEnabled(appId: String): Boolean = appId in included || (appId !in excluded && mirrorNewApps)

    /** Whether the PC gets only the name of [appId], not what its notifications say. */
    fun hidesText(appId: String): Boolean = appId in hidden

    /** Whether a notification of [appId] stays without a popup on the PC at [time]. */
    fun isQuiet(
        appId: String,
        time: LocalTime,
    ): Boolean = appId !in loud && quietHours.contains(time)
}

/** Stores [NotificationAppSettings]. */
interface NotificationAppsRepository {
    val settings: Flow<NotificationAppSettings>

    suspend fun setMirrorNewApps(enabled: Boolean)

    suspend fun setAppEnabled(
        appId: String,
        enabled: Boolean,
    )

    suspend fun setHideText(
        appId: String,
        hide: Boolean,
    )

    suspend fun setDuringQuietHours(
        appId: String,
        allowed: Boolean,
    )

    suspend fun setQuietHours(quietHours: QuietHours)

    /** Remembers an app that posted a notification; [replyable] sticks once true. */
    suspend fun recordSeen(
        appId: String,
        name: String,
        replyable: Boolean,
    )
}

@Singleton
internal class DataStoreNotificationAppsRepository
    @Inject
    constructor(
        private val dataStore: DataStore<Preferences>,
    ) : NotificationAppsRepository {
        override val settings: Flow<NotificationAppSettings> =
            dataStore.data.map { prefs ->
                val included = prefs[INCLUDED].orEmpty()
                val excluded = prefs[EXCLUDED].orEmpty()
                val mirrorNew = prefs[MIRROR_NEW] ?: true
                val quietHours =
                    QuietHours(
                        enabled = prefs[QUIET] ?: false,
                        from = prefs[QUIET_FROM] ?: QuietHours().from,
                        to = prefs[QUIET_TO] ?: QuietHours().to,
                    )
                val hidden = prefs[HIDDEN].orEmpty()
                val loud = prefs[LOUD].orEmpty()
                val base =
                    NotificationAppSettings(mirrorNew, emptyList(), quietHours, included, excluded, hidden, loud)
                val seen = decode(prefs[SEEN])
                base.copy(
                    apps =
                        seen
                            .map { (id, entry) ->
                                NotificationApp(
                                    appId = id,
                                    name = entry.first,
                                    replyable = entry.second,
                                    enabled = base.isEnabled(id),
                                    hideText = id in hidden,
                                    duringQuietHours = id in loud,
                                )
                            }.sortedBy { it.name.lowercase() },
                )
            }

        override suspend fun setMirrorNewApps(enabled: Boolean) {
            dataStore.edit { it[MIRROR_NEW] = enabled }
        }

        override suspend fun setAppEnabled(
            appId: String,
            enabled: Boolean,
        ) {
            dataStore.edit {
                val included = it[INCLUDED].orEmpty()
                val excluded = it[EXCLUDED].orEmpty()
                it[INCLUDED] = if (enabled) included + appId else included - appId
                it[EXCLUDED] = if (enabled) excluded - appId else excluded + appId
            }
        }

        override suspend fun setHideText(
            appId: String,
            hide: Boolean,
        ) = change(HIDDEN, appId, hide)

        override suspend fun setDuringQuietHours(
            appId: String,
            allowed: Boolean,
        ) = change(LOUD, appId, allowed)

        private suspend fun change(
            key: Preferences.Key<Set<String>>,
            appId: String,
            add: Boolean,
        ) {
            dataStore.edit { it[key] = it[key].orEmpty().let { ids -> if (add) ids + appId else ids - appId } }
        }

        override suspend fun setQuietHours(quietHours: QuietHours) {
            dataStore.edit {
                it[QUIET] = quietHours.enabled
                it[QUIET_FROM] = quietHours.from
                it[QUIET_TO] = quietHours.to
            }
        }

        override suspend fun recordSeen(
            appId: String,
            name: String,
            replyable: Boolean,
        ) {
            val known = decode(dataStore.data.first()[SEEN])[appId]
            if (known != null && known.first == name && (known.second || !replyable)) return
            dataStore.edit {
                val seen = decode(it[SEEN]).toMutableMap()
                seen[appId] = name to (replyable || seen[appId]?.second == true)
                it[SEEN] = encode(seen)
            }
        }

        private companion object {
            val INCLUDED = stringSetPreferencesKey("notification_apps_included")
            val EXCLUDED = stringSetPreferencesKey("notification_apps_excluded")
            val HIDDEN = stringSetPreferencesKey("notification_apps_hidden_text")
            val LOUD = stringSetPreferencesKey("notification_apps_during_quiet_hours")
            val QUIET = booleanPreferencesKey("notification_quiet_hours")
            val QUIET_FROM = intPreferencesKey("notification_quiet_hours_from")
            val QUIET_TO = intPreferencesKey("notification_quiet_hours_to")
            val MIRROR_NEW = booleanPreferencesKey("notification_apps_mirror_new")
            val SEEN = stringPreferencesKey("notification_apps_seen")

            fun encode(seen: Map<String, Pair<String, Boolean>>): String =
                JSONObject()
                    .apply {
                        seen.forEach { (id, entry) ->
                            put(id, JSONObject().put("name", entry.first).put("reply", entry.second))
                        }
                    }.toString()

            fun decode(text: String?): Map<String, Pair<String, Boolean>> {
                val json = text?.let { runCatching { JSONObject(it) }.getOrNull() } ?: return emptyMap()
                return json.keys().asSequence().associateWith { id ->
                    val o = json.optJSONObject(id)
                    (o?.optString("name").orEmpty().ifEmpty { id }) to (o?.optBoolean("reply") == true)
                }
            }
        }
    }
