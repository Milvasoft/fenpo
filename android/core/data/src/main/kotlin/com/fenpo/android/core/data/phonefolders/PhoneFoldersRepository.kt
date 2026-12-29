package com.fenpo.android.core.data.phonefolders

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Settings > Folders on your PC.
 *
 * @property folders Tree URIs of the folders the user picked, in that order.
 * @property changes The PC may also add, rename and delete.
 */
data class PhoneFolderSettings(
    val folders: List<String> = emptyList(),
    val changes: Boolean = false,
)

/** Which of the phone's folders the PC sees. */
interface PhoneFoldersRepository {
    val settings: Flow<PhoneFolderSettings>

    suspend fun add(folder: String)

    suspend fun remove(folder: String)

    suspend fun setChanges(allowed: Boolean)
}

/** [PhoneFoldersRepository] in Preferences DataStore. */
@Singleton
internal class DataStorePhoneFoldersRepository
    @Inject
    constructor(
        private val dataStore: DataStore<Preferences>,
    ) : PhoneFoldersRepository {
        override val settings: Flow<PhoneFolderSettings> =
            dataStore.data
                .map { PhoneFolderSettings(folders = it.folders(), changes = it[CHANGES] ?: false) }
                .distinctUntilChanged()

        override suspend fun add(folder: String) = change { it - folder + folder }

        override suspend fun remove(folder: String) = change { it - folder }

        override suspend fun setChanges(allowed: Boolean) {
            dataStore.edit { it[CHANGES] = allowed }
        }

        private suspend fun change(edit: (List<String>) -> List<String>) {
            dataStore.edit { it[FOLDERS] = edit(it.folders()).joinToString(SEPARATOR) }
        }

        private fun Preferences.folders() = this[FOLDERS].orEmpty().split(SEPARATOR).filter { it.isNotEmpty() }

        private companion object {
            /** A URI has no line break in it. */
            const val SEPARATOR = "\n"
            val FOLDERS = stringPreferencesKey("phone_folders")
            val CHANGES = booleanPreferencesKey("phone_folders_changes")
        }
    }
