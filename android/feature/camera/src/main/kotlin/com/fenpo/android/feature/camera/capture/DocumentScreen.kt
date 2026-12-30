package com.fenpo.android.feature.camera.capture

import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathFillType
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.feature.camera.R
import kotlin.math.min
import kotlin.math.roundToInt

/** What the user can do with the pages. */
class DocumentActions(
    val onSelect: (Int) -> Unit = {},
    val onCorner: (Int, Offset) -> Unit = { _, _ -> },
    val onWhiten: (Boolean) -> Unit = {},
    val onRetake: () -> Unit = {},
    val onAdd: () -> Unit = {},
    val onSend: () -> Unit = {},
    val onClose: () -> Unit = {},
)

/**
 * The pages of a document before they go to the PC, always dark like the camera: the picture with the
 * corners of the sheet to move, and below the pages and what can be done. Empty behind the camera app.
 */
@Composable
fun DocumentScreen(
    state: CaptureUiState,
    actions: DocumentActions,
    modifier: Modifier = Modifier,
) {
    val colors = MaterialTheme.colorScheme
    Box(modifier.fillMaxSize().background(colors.surfaceContainerLowest)) {
        if (state.pages.isEmpty()) {
            if (state.working) CircularProgressIndicator(Modifier.align(Alignment.Center))
            return@Box
        }
        Column(Modifier.fillMaxSize().statusBarsPadding().navigationBarsPadding()) {
            Row(
                Modifier.fillMaxWidth().padding(start = 20.dp, end = 8.dp, top = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    stringResource(R.string.capture_corners),
                    Modifier.weight(1f),
                    style = MaterialTheme.typography.bodyMedium,
                    color = colors.onSurface,
                )
                TextButton(onClick = actions.onClose) { Text(stringResource(R.string.capture_close)) }
            }
            Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) {
                if (state.picture != null) {
                    Sheet(state, actions.onCorner)
                }
                if (state.picture == null || state.working) CircularProgressIndicator()
            }
            Controls(state, actions)
        }
    }
}

/** The picture with everything outside the corners darkened. */
@Composable
private fun Sheet(
    state: CaptureUiState,
    onCorner: (Int, Offset) -> Unit,
) {
    val page = state.page ?: return
    val picture = state.picture ?: return
    val image = remember(picture) { picture.asImageBitmap() }
    val primary = MaterialTheme.colorScheme.primary
    val shade = MaterialTheme.colorScheme.scrim.copy(alpha = SHADE)
    val description = stringResource(R.string.capture_page_picture, state.selected + 1)
    val reach = with(LocalDensity.current) { REACH.dp.toPx() }
    val quad by rememberUpdatedState(page.quad)
    val move by rememberUpdatedState(onCorner)
    val enabled = !state.working
    Canvas(
        Modifier
            .fillMaxSize()
            .semantics { contentDescription = description }
            .pointerInput(picture, enabled) {
                if (!enabled) return@pointerInput
                var corner = -1
                var at = Offset.Zero
                detectDragGestures(
                    onDragStart = { start ->
                        val frame =
                            frame(Size(size.width.toFloat(), size.height.toFloat()), picture.width, picture.height)
                        val places = quad.corners.map { frame.at(it) }
                        corner = places.indices.minBy { (places[it] - start).getDistance() }
                        if ((places[corner] - start).getDistance() > reach) corner = -1 else at = places[corner]
                    },
                    onDrag = { change, amount ->
                        if (corner >= 0) {
                            change.consume()
                            at += amount
                            val frame =
                                frame(Size(size.width.toFloat(), size.height.toFloat()), picture.width, picture.height)
                            move(corner, Offset((at.x - frame.left) / frame.width, (at.y - frame.top) / frame.height))
                        }
                    },
                )
            },
    ) {
        val frame = frame(size, picture.width, picture.height)
        drawImage(
            image,
            dstOffset = IntOffset(frame.left.roundToInt(), frame.top.roundToInt()),
            dstSize = IntSize(frame.width.roundToInt(), frame.height.roundToInt()),
        )
        val corners = page.quad.corners.map { frame.at(it) }
        val sheet =
            Path().apply {
                moveTo(corners[0].x, corners[0].y)
                corners.drop(1).forEach { lineTo(it.x, it.y) }
                close()
            }
        val outside =
            Path().apply {
                fillType = PathFillType.EvenOdd
                addRect(frame)
                addPath(sheet)
            }
        drawPath(outside, shade)
        drawPath(sheet, primary, style = Stroke(LINE.dp.toPx()))
        corners.forEach {
            drawCircle(primary.copy(alpha = HANDLE_FILL), HANDLE.dp.toPx(), it)
            drawCircle(primary, HANDLE.dp.toPx(), it, style = Stroke(LINE.dp.toPx()))
        }
    }
}

/** Where the picture is drawn: as large as fits, with room for the corner handles. */
private fun frame(
    canvas: Size,
    width: Int,
    height: Int,
): Rect {
    val scale = min(canvas.width / width, canvas.height / height) * FIT
    val size = Size(width * scale, height * scale)
    return Rect(Offset((canvas.width - size.width) / 2, (canvas.height - size.height) / 2), size)
}

private fun Rect.at(corner: Offset) = Offset(left + corner.x * width, top + corner.y * height)

@Composable
private fun Controls(
    state: CaptureUiState,
    actions: DocumentActions,
) {
    Column(
        Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Row(
            Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            FilterChip(
                selected = state.whiten,
                onClick = { actions.onWhiten(!state.whiten) },
                enabled = !state.working,
                label = { Text(stringResource(R.string.capture_whiten)) },
                leadingIcon = if (state.whiten) ({ ButtonIcon(FenpoIcons.Check) }) else null,
            )
            if (state.pages.size > 1) {
                state.pages.indices.forEach { index ->
                    val name = stringResource(R.string.capture_page, index + 1)
                    FilterChip(
                        selected = index == state.selected,
                        onClick = { actions.onSelect(index) },
                        enabled = !state.working,
                        label = { Text("${index + 1}", Modifier.semantics { contentDescription = name }) },
                    )
                }
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = actions.onRetake, enabled = !state.working, modifier = Modifier.weight(1f)) {
                ButtonLabel(FenpoIcons.Camera, R.string.capture_retake)
            }
            OutlinedButton(onClick = actions.onAdd, enabled = !state.working, modifier = Modifier.weight(1f)) {
                ButtonLabel(FenpoIcons.Plus, R.string.capture_add)
            }
        }
        Button(onClick = actions.onSend, enabled = !state.working, modifier = Modifier.fillMaxWidth()) {
            ButtonLabel(FenpoIcons.Send, R.string.capture_send)
        }
    }
}

@Composable
private fun ButtonLabel(
    @DrawableRes icon: Int,
    @StringRes text: Int,
) {
    ButtonIcon(icon)
    Text(stringResource(text), Modifier.padding(start = 8.dp))
}

@Composable
private fun ButtonIcon(
    @DrawableRes icon: Int,
) = Icon(painterResource(icon), contentDescription = null, modifier = Modifier.size(18.dp))

@Composable
internal fun DiscardDialog(
    onDiscard: () -> Unit,
    onKeep: () -> Unit,
) = AlertDialog(
    onDismissRequest = onKeep,
    title = { Text(stringResource(R.string.capture_discard_title)) },
    text = { Text(stringResource(R.string.capture_discard_text)) },
    confirmButton = { TextButton(onClick = onDiscard) { Text(stringResource(R.string.capture_discard)) } },
    dismissButton = { TextButton(onClick = onKeep) { Text(stringResource(R.string.capture_keep)) } },
)

private const val SHADE = 0.6f
private const val REACH = 48
private const val HANDLE = 12
private const val HANDLE_FILL = 0.35f
private const val LINE = 2.5f
private const val FIT = 0.92f
