package com.fenpo.android.feature.settings

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.connection.phonesettings.PhoneSettingsAccess
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import kotlinx.serialization.Serializable

/** Navigation key of Settings > Brightness and sound from the PC. */
@Serializable
data object FromPcKey : NavKey

/** The screen with what Android says; read again when the user comes back from its settings. */
@Composable
fun FromPcRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val access = remember(context) { PhoneSettingsAccess(context) }
    var brightness by remember { mutableStateOf(access.brightness) }
    var silence by remember { mutableStateOf(access.silence) }
    LifecycleResumeEffect(Unit) {
        brightness = access.brightness
        silence = access.silence
        onPauseOrDispose {}
    }
    FromPcScreen(
        brightnessAllowed = brightness,
        silenceAllowed = silence,
        onBack = onBack,
        onBrightness = { context.openFenpoPage(Settings.ACTION_MANAGE_WRITE_SETTINGS) },
        onSilence = {
            // Fenpo's own switch; some phones only have the list of all apps.
            context.openFenpoPage(DO_NOT_DISTURB_ACCESS_OF_APP, Settings.ACTION_NOTIFICATION_POLICY_ACCESS_SETTINGS)
        },
        modifier = modifier,
    )
}

/** What the PC can set on this phone, and the two things that need the user's permission first. */
@Composable
fun FromPcScreen(
    brightnessAllowed: Boolean,
    silenceAllowed: Boolean,
    onBack: () -> Unit,
    onBrightness: () -> Unit,
    onSilence: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.from_pc_title), onBack = onBack)
        SectionLabel(stringResource(R.string.from_pc_ready))
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp)) {
            FenpoListRow(
                title = stringResource(R.string.from_pc_volumes),
                supporting = stringResource(R.string.from_pc_volumes_text),
                leading = { IconTile(FenpoIcons.VolumeUp) },
            )
        }
        SectionLabel(stringResource(R.string.from_pc_permission))
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp)) {
            Permission(
                FenpoIcons.Sun,
                R.string.from_pc_brightness,
                R.string.from_pc_brightness_text,
                brightnessAllowed,
                onBrightness,
            )
            RowDivider()
            Permission(
                FenpoIcons.DoNotDisturb,
                R.string.from_pc_silence,
                R.string.from_pc_silence_text,
                silenceAllowed,
                onSilence,
            )
        }
        NoteBox(
            text = stringResource(R.string.from_pc_note),
            icon = FenpoIcons.Info,
            modifier = Modifier.padding(16.dp),
            emphasized = false,
        )
    }
}

@Composable
private fun Permission(
    @DrawableRes icon: Int,
    @StringRes title: Int,
    @StringRes text: Int,
    allowed: Boolean,
    onAllow: () -> Unit,
) {
    FenpoListRow(
        title = stringResource(title),
        supporting = stringResource(text),
        leading = { IconTile(icon) },
        trailing = {
            if (allowed) {
                Icon(
                    painterResource(FenpoIcons.Check),
                    contentDescription = stringResource(R.string.from_pc_allowed),
                    tint = FenpoTheme.extendedColors.success,
                )
            } else {
                Button(onClick = onAllow, modifier = Modifier.heightIn(min = 32.dp)) {
                    Text(stringResource(R.string.from_pc_allow), style = MaterialTheme.typography.labelLarge)
                }
            }
        },
    )
}

/** Opens the first of [actions] this phone has, on Fenpo's own page where it can. */
private fun Context.openFenpoPage(vararg actions: String) {
    val fenpo = Uri.fromParts("package", packageName, null)
    val pages = actions.map { Intent(it, fenpo) } + actions.map { Intent(it) }
    pages.firstOrNull { page ->
        runCatching { startActivity(page.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }.isSuccess
    }
}

/** `Settings.ACTION_NOTIFICATION_POLICY_ACCESS_DETAIL_SETTINGS`, which the SDK keeps to system apps. */
private const val DO_NOT_DISTURB_ACCESS_OF_APP = "android.settings.NOTIFICATION_POLICY_ACCESS_DETAIL_SETTINGS"
