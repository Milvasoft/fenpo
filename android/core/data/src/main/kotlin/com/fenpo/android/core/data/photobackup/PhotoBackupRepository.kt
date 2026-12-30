package com.fenpo.android.core.data.photobackup

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.android.core.data.pc.pcInUse
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import java.time.Instant
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Settings > Photo backup, for the PC in use: each has its own, so a photo goes only to a PC the backup was
 * turned on for.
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

/** Settings and progress of the photo backup of the PC in use; both survive restarts. */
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
                    val keys = prefs.keys()
                    PhotoBackupSettings(
                        enabled = prefs[keys.enabled] ?: false,
                        videos = prefs[keys.videos] ?: false,
                        since = Instant.ofEpochMilli(prefs[keys.since] ?: 0),
                    )
                }.distinctUntilChanged()

        override val progress: Flow<PhotoBackupProgress> =
            dataStore.data
                .map { prefs ->
                    val keys = prefs.keys()
                    PhotoBackupProgress(
                        version = prefs[keys.version].orEmpty(),
                        generation = prefs[keys.generation] ?: 0,
                        done = prefs[keys.done].orEmpty().split(SEPARATOR).mapNotNull { it.toLongOrNull() },
                        failed = decodeFailed(prefs[keys.failed].orEmpty()),
                        lastAt = prefs[keys.lastAt]?.let(Instant::ofEpochMilli),
                    )
                }.distinctUntilChanged()

        override suspend fun setEnabled(enabled: Boolean) {
            if (settings.first().enabled == enabled) return
            dataStore.edit { prefs ->
                val keys = prefs.keys()
                prefs[keys.enabled] = enabled
                if (!enabled) return@edit
                prefs[keys.since] = System.currentTimeMillis()
                keys.progress.forEach { prefs.remove(it) }
            }
        }

        override suspend fun setVideos(enabled: Boolean) {
            dataStore.edit { it[it.keys().videos] = enabled }
        }

        override suspend fun saveProgress(progress: PhotoBackupProgress) {
            dataStore.edit { prefs ->
                val keys = prefs.keys()
                prefs[keys.version] = progress.version
                prefs[keys.generation] = progress.generation
                prefs[keys.done] = progress.done.joinToString(SEPARATOR)
                prefs[keys.failed] =
                    progress.failed.entries.joinToString(SEPARATOR) { (id, count) -> "$id$COUNT$count" }
                progress.lastAt?.let { prefs[keys.lastAt] = it.toEpochMilli() }
            }
        }

        private fun decodeFailed(text: String): Map<Long, Int> =
            text
                .split(SEPARATOR)
                .mapNotNull { entry ->
                    val id = entry.substringBefore(COUNT).toLongOrNull() ?: return@mapNotNull null
                    id to (entry.substringAfter(COUNT).toIntOrNull() ?: 0)
                }.toMap()

        private fun Preferences.keys() = PhotoBackupKeys(pcInUse()?.number ?: 0)

        private companion object {
            const val SEPARATOR = ","
            const val COUNT = ":"
        }
    }

/** Where the backup of the PC with this [PairedPc.number] is stored; 0 has the names from when there was one only. */
internal class PhotoBackupKeys(
    number: Int,
) {
    private val end = if (number == 0) "" else "_$number"

    val enabled = booleanPreferencesKey("photo_backup_enabled$end")
    val videos = booleanPreferencesKey("photo_backup_videos$end")
    val since = longPreferencesKey("photo_backup_since$end")
    val version = stringPreferencesKey("photo_backup_media_version$end")
    val generation = longPreferencesKey("photo_backup_generation$end")
    val done = stringPreferencesKey("photo_backup_done$end")
    val failed = stringPreferencesKey("photo_backup_failed$end")
    val lastAt = longPreferencesKey("photo_backup_last_at$end")

    val progress = listOf(version, generation, done, failed, lastAt)
    val all = progress + listOf(enabled, videos, since)
}
