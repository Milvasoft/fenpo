package com.fenpo.android.feature.pairing

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.notifications.NotificationMirror
import com.fenpo.android.core.data.permissions.AppPermission
import com.fenpo.android.core.data.permissions.PermissionChecker
import com.fenpo.android.core.data.settings.SettingsRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.transformLatest
import kotlinx.coroutines.launch
import javax.inject.Inject
import kotlin.time.Duration.Companion.seconds

/**
 * One row of the Permissions screen.
 *
 * @property stopped Granted, but Android does not run what it is for (notification access).
 */
data class PermissionItem(
    val permission: AppPermission,
    val granted: Boolean,
    val stopped: Boolean = false,
)

/** Keeps the permission list current; [refresh] runs whenever the screen resumes. */
@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class PermissionsViewModel
    @Inject
    constructor(
        private val checker: PermissionChecker,
        private val mirror: NotificationMirror,
        private val settingsRepository: SettingsRepository,
    ) : ViewModel() {
        private val granted = MutableStateFlow(read())

        /** Android starts an allowed listener with the app; only one that stays away is a problem. */
        private val stopped =
            mirror.listening.transformLatest { listening ->
                emit(false)
                if (!listening) {
                    delay(LISTENER_STARTS_WITHIN)
                    emit(true)
                }
            }

        val items: StateFlow<List<PermissionItem>> =
            combine(granted, stopped) { granted, stopped ->
                AppPermission.shown.map {
                    val listener = it == AppPermission.NOTIFICATION_ACCESS
                    PermissionItem(it, granted = it in granted, stopped = listener && it in granted && stopped)
                }
            }.stateIn(
                viewModelScope,
                SharingStarted.WhileSubscribed(5_000),
                AppPermission.shown.map { PermissionItem(it, granted = it in granted.value) },
            )

        /** Re-reads every permission, e.g. after the user comes back from system Settings. */
        fun refresh() {
            granted.value = read()
            if (AppPermission.NOTIFICATION_ACCESS in granted.value) mirror.listenAgain()
        }

        /** "Later": the home screen does not remind of what is missing now, only of something new. */
        fun skipMissing() {
            val missing = AppPermission.shown.toSet() - granted.value
            // Outlives this screen, which closes with the same tap.
            viewModelScope.launch(NonCancellable) { settingsRepository.setSkippedPermissions(missing) }
        }

        private fun read(): Set<AppPermission> = AppPermission.shown.filter(checker::isGranted).toSet()

        private companion object {
            val LISTENER_STARTS_WITHIN = 5.seconds
        }
    }
