package com.fenpo.android.feature.remote

import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.connection.R as ConnectionR

/** Says why the PC does not take input now, if it does not. */
@Composable
internal fun AvailabilityNote(
    availability: RemoteAvailability,
    modifier: Modifier = Modifier,
) {
    val text =
        when (availability) {
            RemoteAvailability.AVAILABLE -> return
            RemoteAvailability.NOT_CONNECTED -> ConnectionR.string.pc_not_connected
            RemoteAvailability.UNSUPPORTED -> ConnectionR.string.pc_update_needed
        }
    NoteBox(
        text = stringResource(text),
        icon = FenpoIcons.Info,
        modifier = modifier.padding(horizontal = 16.dp, vertical = 8.dp),
    )
}
