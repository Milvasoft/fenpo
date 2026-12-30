package com.fenpo.android.feature.settings

import android.text.format.DateFormat
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TimeInput
import androidx.compose.material3.rememberTimePickerState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.data.notifications.NotificationApp
import com.fenpo.android.core.data.notifications.NotificationAppSettings
import com.fenpo.android.core.data.notifications.NotificationAppsRepository
import com.fenpo.android.core.data.notifications.QuietHours
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.FileTypeBadge
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import java.time.LocalTime
import java.time.format.DateTimeFormatter
import javax.inject.Inject

/** Navigation key of "Apps that send notifications". */
@Serializable
data object NotificationAppsKey : NavKey

@HiltViewModel
class NotificationAppsViewModel
    @Inject
    constructor(
        private val repository: NotificationAppsRepository,
    ) : ViewModel() {
        val settings: StateFlow<NotificationAppSettings> =
            repository.settings.stateIn(
                viewModelScope,
                SharingStarted.WhileSubscribed(5_000),
                NotificationAppSettings(),
            )

        fun setMirrorNewApps(enabled: Boolean) {
            viewModelScope.launch { repository.setMirrorNewApps(enabled) }
        }

        fun setAppEnabled(
            appId: String,
            enabled: Boolean,
        ) {
            viewModelScope.launch { repository.setAppEnabled(appId, enabled) }
        }

        fun setHideText(
            appId: String,
            hide: Boolean,
        ) {
            viewModelScope.launch { repository.setHideText(appId, hide) }
        }

        fun setDuringQuietHours(
            appId: String,
            allowed: Boolean,
        ) {
            viewModelScope.launch { repository.setDuringQuietHours(appId, allowed) }
        }

        fun setQuietHours(quietHours: QuietHours) {
            viewModelScope.launch { repository.setQuietHours(quietHours) }
        }
    }

/** "Apps that send notifications" with its view model. */
@Composable
fun NotificationAppsRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: NotificationAppsViewModel = hiltViewModel(),
) {
    val settings by viewModel.settings.collectAsStateWithLifecycle()
    NotificationAppsScreen(
        settings = settings,
        onBack = onBack,
        onMirrorNewApps = viewModel::setMirrorNewApps,
        onAppEnable = viewModel::setAppEnabled,
        onHideText = viewModel::setHideText,
        onDuringQuietHours = viewModel::setDuringQuietHours,
        onQuietHours = viewModel::setQuietHours,
        modifier = modifier,
    )
}

/**
 * Apps that send notifications (design: "Bildirim gönderen uygulamalar"): whether new apps are on,
 * the quiet hours, then every app seen so far with what the PC can do with it, and the note about
 * one-time codes. Tapping an app opens its rules.
 *
 * @param openRules The app whose rules show initially; used by screenshot tests.
 */
@Composable
fun NotificationAppsScreen(
    settings: NotificationAppSettings,
    onBack: () -> Unit,
    onMirrorNewApps: (Boolean) -> Unit,
    onAppEnable: (String, Boolean) -> Unit,
    modifier: Modifier = Modifier,
    onHideText: (String, Boolean) -> Unit = { _, _ -> },
    onDuringQuietHours: (String, Boolean) -> Unit = { _, _ -> },
    onQuietHours: (QuietHours) -> Unit = {},
    openRules: String? = null,
) {
    var rulesOf by rememberSaveable { mutableStateOf(openRules) }
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.notification_apps_title), onBack = onBack)
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp)) {
            SwitchRow(
                title = stringResource(R.string.notification_apps_new),
                supporting = stringResource(R.string.notification_apps_new_summary),
                checked = settings.mirrorNewApps,
                onChange = onMirrorNewApps,
            )
            RowDivider()
            QuietHoursRows(settings.quietHours, onQuietHours)
        }
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp).fillMaxWidth()) {
            if (settings.apps.isEmpty()) {
                Text(
                    text = stringResource(R.string.notification_apps_empty),
                    modifier = Modifier.padding(16.dp),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            settings.apps.forEachIndexed { index, app ->
                if (index > 0) RowDivider()
                AppRow(app, onAppEnable, onOpen = { rulesOf = app.appId })
            }
        }
        NoteBox(
            text = stringResource(R.string.notification_apps_otp_note),
            icon = FenpoIcons.Info,
            modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 16.dp),
        )
    }
    settings.apps.firstOrNull { it.appId == rulesOf }?.let { app ->
        AppRulesDialog(
            app = app,
            onHideText = { onHideText(app.appId, it) },
            onDuringQuietHours = { onDuringQuietHours(app.appId, it) },
            onDismiss = { rulesOf = null },
        )
    }
}

@Composable
private fun ColumnScope.QuietHoursRows(
    quietHours: QuietHours,
    onChange: (QuietHours) -> Unit,
) {
    var choosing by rememberSaveable { mutableStateOf<String?>(null) }
    SwitchRow(
        title = stringResource(R.string.quiet_hours),
        supporting = stringResource(R.string.quiet_hours_summary),
        checked = quietHours.enabled,
        onChange = { onChange(quietHours.copy(enabled = it)) },
    )
    AnimatedVisibility(visible = quietHours.enabled) {
        Row(
            modifier = Modifier.padding(start = 16.dp, end = 16.dp, bottom = 12.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            OutlinedButton(onClick = { choosing = FROM }) {
                Text(stringResource(R.string.quiet_hours_from, timeText(quietHours.from)))
            }
            OutlinedButton(onClick = { choosing = TO }) {
                Text(stringResource(R.string.quiet_hours_to, timeText(quietHours.to)))
            }
        }
    }
    when (choosing) {
        FROM -> {
            TimeDialog(R.string.quiet_hours_from_title, quietHours.from, onDismiss = { choosing = null }) {
                onChange(quietHours.copy(from = it))
            }
        }

        TO -> {
            TimeDialog(R.string.quiet_hours_to_title, quietHours.to, onDismiss = { choosing = null }) {
                onChange(quietHours.copy(to = it))
            }
        }
    }
}

/** [minutes] after midnight as the phone writes times. */
@Composable
private fun timeText(minutes: Int): String {
    val pattern = if (DateFormat.is24HourFormat(LocalContext.current)) "HH:mm" else "h:mm a"
    val locale = LocalConfiguration.current.locales[0]
    return LocalTime.of(minutes / 60, minutes % 60).format(DateTimeFormatter.ofPattern(pattern, locale))
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun TimeDialog(
    title: Int,
    minutes: Int,
    onDismiss: () -> Unit,
    onChoose: (Int) -> Unit,
) {
    val state = rememberTimePickerState(minutes / 60, minutes % 60)
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(title)) },
        text = { TimeInput(state) },
        confirmButton = {
            TextButton(
                onClick = {
                    onChoose(state.hour * 60 + state.minute)
                    onDismiss()
                },
            ) { Text(stringResource(R.string.apply)) }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
    )
}

@Composable
private fun AppRulesDialog(
    app: NotificationApp,
    onHideText: (Boolean) -> Unit,
    onDuringQuietHours: (Boolean) -> Unit,
    onDismiss: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(app.name) },
        text = {
            Column {
                RuleRow(R.string.rule_hide_text, R.string.rule_hide_text_summary, app.hideText, onHideText)
                RuleRow(R.string.rule_loud, R.string.rule_loud_summary, app.duringQuietHours, onDuringQuietHours)
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.done)) } },
    )
}

@Composable
private fun RuleRow(
    title: Int,
    summary: Int,
    checked: Boolean,
    onChange: (Boolean) -> Unit,
) {
    val colors = MaterialTheme.colorScheme
    Row(
        modifier =
            Modifier
                .fillMaxWidth()
                .selectable(selected = checked, role = Role.Switch) { onChange(!checked) }
                .padding(vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f).padding(end = 16.dp)) {
            Text(stringResource(title), color = colors.onSurface, style = MaterialTheme.typography.bodyLarge)
            Text(stringResource(summary), style = MaterialTheme.typography.bodyMedium)
        }
        Switch(checked = checked, onCheckedChange = null)
    }
}

private const val FROM = "from"
private const val TO = "to"

@Composable
private fun AppRow(
    app: NotificationApp,
    onAppEnable: (String, Boolean) -> Unit,
    onOpen: () -> Unit,
) {
    val colors = MaterialTheme.colorScheme
    val locale = LocalConfiguration.current.locales[0]
    val status =
        when {
            !app.enabled -> R.string.notification_apps_off
            app.hideText -> R.string.notification_apps_hidden
            app.replyable -> R.string.notification_apps_replyable
            else -> R.string.notification_apps_shown
        }
    FenpoListRow(
        title = app.name,
        supporting = stringResource(status),
        trailing = {
            Switch(
                checked = app.enabled,
                onCheckedChange = { onAppEnable(app.appId, it) },
                modifier = Modifier.semantics { contentDescription = app.name },
            )
        },
        modifier = Modifier.clickable(onClick = onOpen),
        leading = {
            FileTypeBadge(
                label = app.name.take(1).uppercase(locale),
                containerColor = colors.secondaryContainer,
                contentColor = colors.onSecondaryContainer,
            )
        },
    )
}

/** A row whose whole width turns its switch. */
@Composable
internal fun SwitchRow(
    title: String,
    supporting: String,
    checked: Boolean,
    onChange: (Boolean) -> Unit,
    leading: (@Composable () -> Unit)? = null,
) {
    FenpoListRow(
        title = title,
        supporting = supporting,
        leading = leading,
        trailing = { Switch(checked = checked, onCheckedChange = null) },
        modifier = Modifier.selectable(selected = checked, role = Role.Switch) { onChange(!checked) },
    )
}
