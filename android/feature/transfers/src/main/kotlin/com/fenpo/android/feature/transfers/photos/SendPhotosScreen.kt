package com.fenpo.android.feature.transfers.photos

import android.graphics.Bitmap
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.PageSize
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.findRootCoordinates
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.round
import androidx.compose.ui.unit.toSize
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.connection.photos.LatestPhoto
import com.fenpo.android.core.connection.transfer.SendResult
import com.fenpo.android.core.data.permissions.PhotoLibraryAccess
import com.fenpo.android.core.data.permissions.PhotoPermissions
import com.fenpo.android.core.designsystem.component.ColumnsFrom
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.format.relativeTime
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.feature.transfers.R
import com.fenpo.protocol.v1.PhotoThrow
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import java.time.Instant
import com.fenpo.android.core.connection.R as ConnectionR

/** Navigation key of Home > Send photos. */
@Serializable
data object SendPhotosKey : NavKey

/** Home > Send photos with its view model. */
@Composable
fun SendPhotosRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: SendPhotosViewModel = hiltViewModel(),
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    LifecycleResumeEffect(Unit) {
        viewModel.refresh()
        onPauseOrDispose {}
    }
    val tell: (SendResult) -> Unit = { result ->
        val message =
            when (result) {
                SendResult.STARTED -> null
                SendResult.NEEDS_WIFI -> R.string.photos_need_wifi
                SendResult.UNSUPPORTED -> ConnectionR.string.pc_update_needed
                SendResult.NOTHING_TO_SEND -> ConnectionR.string.send_file_unreadable
                SendResult.NOT_CONNECTED -> ConnectionR.string.pc_not_connected
            }
        if (message != null) Toast.makeText(context, message, Toast.LENGTH_SHORT).show()
    }
    val choose =
        rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia()) { uris ->
            if (uris.isNotEmpty()) scope.launch { tell(viewModel.sendChosen(uris)) }
        }
    val ask =
        rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { viewModel.refresh() }
    SendPhotosScreen(
        state = state,
        picture = viewModel::picture,
        shownBefore = viewModel::shownBefore,
        onBack = onBack,
        onThrow = { photo, thrown -> scope.launch { tell(viewModel.send(photo, thrown)) } },
        onChoose = {
            choose.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo))
        },
        onAllow = { ask.launch(PhotoPermissions.request) },
        modifier = modifier,
    )
}

/**
 * The latest photos as large cards. One flicked upwards leaves the screen the way the finger went and arrives on
 * the PC; the button on the card does the same for who cannot or does not want to flick. The gallery, with
 * videos and several at once, is one tap away.
 */
@Composable
fun SendPhotosScreen(
    state: SendPhotosUiState,
    picture: suspend (LatestPhoto) -> Bitmap?,
    shownBefore: (LatestPhoto) -> Bitmap?,
    onBack: () -> Unit,
    onThrow: (LatestPhoto, PhotoThrow) -> Unit,
    onChoose: () -> Unit,
    onAllow: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val haptics = LocalHapticFeedback.current
    val scope = rememberCoroutineScope()
    val currentOnThrow by rememberUpdatedState(onThrow)
    val hand =
        remember(scope) {
            ThrowState(
                scope = scope,
                onThrow = { photo, thrown -> currentOnThrow(photo, thrown) },
                tick = { haptics.performHapticFeedback(HapticFeedbackType.LongPress) },
            )
        }
    var origin by remember { mutableStateOf<LayoutCoordinates?>(null) }
    Box(
        modifier.fillMaxSize().onGloballyPositioned {
            origin = it
            hand.screen = it.findRootCoordinates().size.toSize()
        },
    ) {
        Column(Modifier.fillMaxSize()) {
            FenpoSubTopBar(title = stringResource(R.string.photos_title), onBack = onBack)
            val photos = state.photos
            when {
                state.access == PhotoLibraryAccess.DENIED -> {
                    NoPhotos(
                        text = stringResource(R.string.photos_allow_text),
                        modifier = Modifier.weight(1f),
                        onAllow = onAllow,
                    )
                }

                photos == null -> {
                    Box(Modifier.weight(1f))
                }

                photos.isEmpty() -> {
                    NoPhotos(text = stringResource(R.string.photos_empty), modifier = Modifier.weight(1f))
                }

                else -> {
                    PhotoRow(state, photos, picture, shownBefore, hand, Modifier.weight(1f))
                    Text(
                        text = stringResource(if (state.phone) R.string.photos_hint_phone else R.string.photos_hint),
                        modifier = Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 12.dp),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        textAlign = TextAlign.Center,
                    )
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, bottom = 16.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally),
            ) {
                FilledTonalButton(onClick = onChoose) { Text(stringResource(R.string.photos_choose)) }
                if (state.access == PhotoLibraryAccess.LIMITED) {
                    TextButton(onClick = onAllow) { Text(stringResource(R.string.photos_more)) }
                }
            }
        }
        val loose = hand.card
        val from = origin?.takeIf { it.isAttached }?.positionInRoot()
        if (loose != null && from != null) {
            val size = with(LocalDensity.current) { loose.home.size.toDpSize() }
            Image(
                bitmap = loose.picture,
                contentDescription = null,
                modifier =
                    Modifier
                        .offset { (loose.home.topLeft - from + hand.offset).round() }
                        .size(size)
                        // Leans a little to where it is pulled, like paper held at its lower edge.
                        .graphicsLayer { rotationZ = (hand.offset.x / this.size.width * LEAN).coerceIn(-LEAN, LEAN) }
                        .clip(CARD),
                contentScale = ContentScale.Crop,
            )
        }
    }
}

@Composable
private fun PhotoRow(
    state: SendPhotosUiState,
    photos: List<LatestPhoto>,
    picture: suspend (LatestPhoto) -> Bitmap?,
    shownBefore: (LatestPhoto) -> Bitmap?,
    hand: ThrowState,
    modifier: Modifier = Modifier,
) {
    BoxWithConstraints(modifier.fillMaxWidth()) {
        HorizontalPager(
            state = rememberPagerState { photos.size },
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(horizontal = 32.dp),
            // Several beside each other where there is room.
            pageSize = if (maxWidth >= ColumnsFrom) PageSize.Fixed(360.dp) else PageSize.Fill,
            pageSpacing = 12.dp,
            key = { photos[it].uri.toString() },
        ) { page ->
            val photo = photos[page]
            PhotoCard(
                photo = photo,
                picture = picture,
                shownBefore = shownBefore,
                hand = hand,
                sent = photo.uri in state.sent,
                now = state.now,
            )
        }
    }
}

@Composable
private fun PhotoCard(
    photo: LatestPhoto,
    picture: suspend (LatestPhoto) -> Bitmap?,
    shownBefore: (LatestPhoto) -> Bitmap?,
    hand: ThrowState,
    sent: Boolean,
    now: Instant,
) {
    val currentPicture by rememberUpdatedState(picture)
    val image by produceState(remember(photo) { shownBefore(photo)?.asImageBitmap() }, photo) {
        if (value == null) value = currentPicture(photo)?.asImageBitmap()
    }
    var place by remember { mutableStateOf<LayoutCoordinates?>(null) }
    val card = {
        val shown = image
        val bounds = place?.takeIf { it.isAttached }?.let(::wholeBounds)
        if (shown != null && bounds != null) LooseCard(photo, shown, bounds) else null
    }
    val away = hand.card?.photo == photo
    // Thrown, it is back in the row a moment later: the photo itself stays on the phone.
    val back = remember { Animatable(1f) }
    LaunchedEffect(sent, away) {
        if (sent && !away) {
            back.animateTo(1f, tween(BACK_MILLIS))
        } else if (sent) {
            back.snapTo(0f)
        }
    }
    val description = stringResource(R.string.photos_photo, relativeTime(photo.takenAt, now))
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        val shown = image
        val content =
            if (shown == null) {
                Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surfaceContainerHigh, CARD)
            } else {
                // As large as the row lets it, also a small one.
                Modifier.aspectRatio(shown.width.toFloat() / shown.height)
            }
        Box(
            modifier =
                Modifier
                    .onGloballyPositioned { place = it }
                    .throwable(photo, hand, card)
                    .graphicsLayer { alpha = if (away) 0f else back.value }
                    .semantics { contentDescription = description }
                    .then(content),
        ) {
            if (shown != null) {
                Image(
                    bitmap = shown,
                    contentDescription = null,
                    modifier = Modifier.fillMaxSize().clip(CARD),
                    contentScale = ContentScale.Crop,
                )
                if (sent) {
                    Surface(
                        modifier = Modifier.align(Alignment.TopStart).padding(12.dp),
                        shape = MaterialTheme.shapes.extraLarge,
                        color = MaterialTheme.colorScheme.surface,
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Icon(painterResource(FenpoIcons.Check), null, Modifier.size(18.dp))
                            Text(stringResource(R.string.photos_sent), style = MaterialTheme.typography.labelLarge)
                        }
                    }
                }
                Button(
                    onClick = { card()?.let(hand::send) },
                    modifier = Modifier.align(Alignment.BottomEnd).padding(12.dp),
                ) {
                    Icon(painterResource(FenpoIcons.Send), null, Modifier.size(20.dp))
                    Text(stringResource(R.string.photos_send), Modifier.padding(start = 8.dp))
                }
            }
        }
    }
}

/** Also the part the row cuts off: the photo leaves whole. */
private fun wholeBounds(place: LayoutCoordinates): Rect = Rect(place.positionInRoot(), place.size.toSize())

@Composable
private fun NoPhotos(
    text: String,
    modifier: Modifier = Modifier,
    onAllow: (() -> Unit)? = null,
) {
    Column(
        modifier = modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        NoteBox(text = text, icon = FenpoIcons.Photo, emphasized = false)
        if (onAllow != null) Button(onClick = onAllow) { Text(stringResource(R.string.photos_allow)) }
    }
}

private val CARD = RoundedCornerShape(28.dp)

/** Degrees at a whole card's width to the side. */
private const val LEAN = 8f
private const val BACK_MILLIS = 260
