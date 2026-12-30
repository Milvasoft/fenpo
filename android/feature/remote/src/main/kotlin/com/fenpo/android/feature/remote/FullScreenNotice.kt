package com.fenpo.android.feature.remote

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalInspectionMode
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp

/** One of the ways on from a [FullScreenNotice]. */
internal class NoticeAction(
    val label: String,
    val onClick: () -> Unit,
)

/**
 * A card in the middle of a full screen view that says what is wrong and what to do, or that it is on
 * its way.
 *
 * @param busy Shows that Fenpo works on it by itself.
 * @param other A second way on, beside [main].
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun FullScreenNotice(
    text: String,
    onClose: () -> Unit,
    modifier: Modifier = Modifier,
    busy: Boolean = false,
    main: NoticeAction? = null,
    other: NoticeAction? = null,
) {
    Box(modifier.fillMaxSize().safeDrawingPadding(), contentAlignment = Alignment.Center) {
        Column(
            modifier =
                Modifier
                    .padding(24.dp)
                    .widthIn(max = 460.dp)
                    .clip(RoundedCornerShape(28.dp))
                    .background(MaterialTheme.colorScheme.surfaceContainerHigh)
                    .verticalScroll(rememberScrollState())
                    .padding(24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            if (busy) Busy()
            Text(
                text = text,
                style = MaterialTheme.typography.bodyLarge,
                color = MaterialTheme.colorScheme.onSurface,
                textAlign = TextAlign.Center,
            )
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally)) {
                TextButton(onClick = onClose) { Text(stringResource(R.string.pc_screen_close)) }
                other?.let { TextButton(onClick = it.onClick) { Text(it.label) } }
                main?.let { Button(onClick = it.onClick) { Text(it.label) } }
            }
        }
    }
}

/** It never comes to rest, which a picture of the screen waits for; there it stands still. */
@Composable
private fun Busy() {
    if (LocalInspectionMode.current) CircularProgressIndicator(progress = { 0.7f }) else CircularProgressIndicator()
}
