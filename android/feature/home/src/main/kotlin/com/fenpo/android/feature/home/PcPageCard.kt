package com.fenpo.android.feature.home

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.net.toUri
import com.fenpo.android.core.connection.openitem.PcPage
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import java.util.Locale

/** The page open on the PC: what it is called, where it is open, how far a video is, and the button to go on here. */
@Composable
fun PcPageCard(
    page: PcPage,
    onOpen: () -> Unit,
    modifier: Modifier = Modifier,
) {
    FenpoCard(modifier = modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically) {
                IconTile(if (page.positionMs == null) FenpoIcons.Globe else FenpoIcons.Play)
                Column(Modifier.weight(1f)) {
                    Text(
                        text = page.title,
                        style = MaterialTheme.typography.titleMedium,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                    val detail = listOfNotNull(page.app.ifEmpty { null }, page.positionMs?.let(::positionText))
                    if (detail.isNotEmpty()) {
                        Text(
                            text = detail.joinToString(" · "),
                            style = MaterialTheme.typography.bodyMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                }
            }
            FilledTonalButton(onClick = onOpen, modifier = Modifier.fillMaxWidth()) {
                Text(stringResource(R.string.pc_page_open))
            }
        }
    }
}

/** 4:07, or 1:04:07 from an hour on. */
internal fun positionText(positionMs: Long): String {
    val seconds = positionMs / 1000
    val rest = String.format(Locale.ROOT, "%02d", seconds % 60)
    val hours = seconds / 3600
    val minutes = seconds / 60 % 60
    return if (hours == 0L) "$minutes:$rest" else String.format(Locale.ROOT, "%d:%02d:%s", hours, minutes, rest)
}

/** Opens [page] in the phone's browser, or the app that takes its links; `false` when there is none. */
internal fun Context.openPage(page: PcPage): Boolean =
    try {
        startActivity(Intent(Intent.ACTION_VIEW, page.url.toUri()).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        true
    } catch (_: ActivityNotFoundException) {
        false
    }
