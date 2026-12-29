package com.fenpo.android.core.data.photobackup

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import java.time.Instant
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Settings > Photo backup.
 *
 * @property videos Videos go too; they are large.
 * @property since When it was turned on: older photos stay on the phone only.
 */
data class PhotoBackupSettings(
    val enabled: Boolean = false,
    val videos: Boolean = false,
    val since: Instant = Instant.EPOCH,
)

/**
 * How far the backup is.
 *
 * @property version MediaStore's version; with another one [generation], [done] and [failed] mean nothing.
 * @property generation MediaStore generation of the last item looked at. Several can share one, so
 *   what is new has this one or a later one and is neither in [done] nor in [failed].
 * @property done Ids handled lately: a photo that is edited or marked gets a new generation.
 * @property failed Ids that did not get through yet with how many attempts count against them, the
 *   one tried longest ago first.
 * @property lastAt When the PC last got a photo.
 */
data class PhotoBackupProgress(
    val version: String = "",
    val generation: Long = 0,
    val done: List<Long> = emptyList(),
    val failed: Map<Long, Int> = emptyMap(),
    val lastAt: Instant? = null,
)

/** Settings and progress of the photo backup; both survive restarts. */
interface PhotoBackupRepository {
    val settings: Flow<PhotoBackupSettings>

    val progress: Flow<PhotoBackupProgress>

    /** Turning it on starts from now: what is on the phone already does not go. */
    suspend fun setEnabled(enabled: Boolean)

    suspend fun setVideos(enabled: Boolean)

    suspend fun saveProgress(progress: PhotoBackupProgress)
}

/** [PhotoBackupRepository] in Preferences DataStore. */
@Singleton
internal class DataStorePhotoBackupRepository
    @Inject
    constructor(
        private val dataStore: DataStore<Preferences>,
    ) : PhotoBackupRepository {
        override val settings: Flow<PhotoBackupSettings> =
            dataStore.data
                .map { prefs ->
                    PhotoBackupSettings(
                        enabled = prefs[ENABLED] ?: false,
                        videos = prefs[VIDEOS] ?: false,
                        since = Instant.ofEpochMilli(prefs[SINCE] ?: 0),
                    )
                }.distinctUntilChanged()

        override val progress: Flow<PhotoBackupProgress> =
            dataStore.data
                .map { prefs ->
                    PhotoBackupProgress(
                        version = prefs[VERSION].orEmpty(),
                        generation = prefs[GENERATION] ?: 0,
                        done = prefs[DONE].orEmpty().split(SEPARATOR).mapNotNull { it.toLongOrNull() },
                        failed = decodeFailed(prefs[FAILED].orEmpty()),
                        lastAt = prefs[LAST_AT]?.let(Instant::ofEpochMilli),
                    )
                }.distinctUntilChanged()

        override suspend fun setEnabled(enabled: Boolean) {
            if (settings.first().enabled == enabled) return
            dataStore.edit { prefs ->
                prefs[ENABLED] = enabled
                if (!enabled) return@edit
                prefs[SINCE] = System.currentTimeMillis()
                listOf(VERSION, GENERATION, DONE, FAILED, LAST_AT).forEach { prefs.remove(it) }
            }
        }

        override suspend fun setVideos(enabled: Boolean) {
            dataStore.edit { it[VIDEOS] = enabled }
        }

        override suspend fun saveProgress(progress: PhotoBackupProgress) {
            dataStore.edit { prefs ->
                prefs[VERSION] = progress.version
                prefs[GENERATION] = progress.generation
                prefs[DONE] = progress.done.joinToString(SEPARATOR)
                prefs[FAILED] = progress.failed.entries.joinToString(SEPARATOR) { (id, count) -> "$id$COUNT$count" }
                progress.lastAt?.let { prefs[LAST_AT] = it.toEpochMilli() }
            }
        }

        private fun decodeFailed(text: String): Map<Long, Int> =
            text
                .split(SEPARATOR)
                .mapNotNull { entry ->
                    val id = entry.substringBefore(COUNT).toLongOrNull() ?: return@mapNotNull null
                    id to (entry.substringAfter(COUNT).toIntOrNull() ?: 0)
                }.toMap()

        private companion object {
            const val SEPARATOR = ","
            const val COUNT = ":"
            val ENABLED = booleanPreferencesKey("photo_backup_enabled")
            val VIDEOS = booleanPreferencesKey("photo_backup_videos")
            val SINCE = longPreferencesKey("photo_backup_since")
            val VERSION = stringPreferencesKey("photo_backup_media_version")
            val GENERATION = longPreferencesKey("photo_backup_generation")
            val DONE = stringPreferencesKey("photo_backup_done")
            val FAILED = stringPreferencesKey("photo_backup_failed")
            val LAST_AT = longPreferencesKey("photo_backup_last_at")
        }
    }
