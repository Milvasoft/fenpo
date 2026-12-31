package com.fenpo.android.feature.transfers.photos

import android.content.Context
import android.graphics.Bitmap
import android.net.Uri
import android.util.LruCache
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.photos.LatestPhoto
import com.fenpo.android.core.connection.photos.LatestPhotos
import com.fenpo.android.core.connection.transfer.SendResult
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.permissions.PhotoLibraryAccess
import com.fenpo.android.core.data.permissions.PhotoPermissions
import com.fenpo.protocol.v1.PhotoThrow
import dagger.hilt.android.lifecycle.HiltViewModel
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.time.Instant
import javax.inject.Inject

/**
 * @property photos `null` until they are read.
 * @property sent Those on their way to the PC since the screen was opened.
 */
data class SendPhotosUiState(
    val access: PhotoLibraryAccess = PhotoLibraryAccess.DENIED,
    val photos: List<LatestPhoto>? = null,
    val sent: Set<Uri> = emptySet(),
    val now: Instant = Instant.now(),
    val phone: Boolean = false,
)

/** "Send photos": the latest photos of the phone, thrown to the PC one at a time or chosen from the gallery. */
@HiltViewModel
class SendPhotosViewModel
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val latestPhotos: LatestPhotos,
        private val transferManager: TransferManager,
    ) : ViewModel() {
        private val _state = MutableStateFlow(SendPhotosUiState(PhotoPermissions.access(context)))
        val state: StateFlow<SendPhotosUiState> = _state.asStateFlow()

        /** A new photo or the permission can have come while the screen was away. */
        fun refresh() {
            viewModelScope.launch {
                val access = PhotoPermissions.access(context)
                val photos = latestPhotos.list()
                _state.update {
                    it.copy(
                        access = access,
                        photos = photos,
                        now = Instant.now(),
                        phone =
                            transferManager.phone != null,
                    )
                }
            }
        }

        /** The last pictures shown, so that going back to a photo does not show an empty card first. */
        private val pictures = LruCache<Uri, Bitmap>(KEPT)

        fun shownBefore(photo: LatestPhoto): Bitmap? = pictures[photo.uri]

        suspend fun picture(photo: LatestPhoto): Bitmap? =
            shownBefore(photo)
                ?: latestPhotos.picture(photo.uri, CARD_PX)?.also { pictures.put(photo.uri, it) }

        suspend fun send(
            photo: LatestPhoto,
            thrown: PhotoThrow,
        ): SendResult {
            val result = latestPhotos.send(photo.uri, thrown)
            if (result == SendResult.STARTED) _state.update { it.copy(sent = it.sent + photo.uri) }
            return result
        }

        /** What the photo picker returned. */
        suspend fun sendChosen(uris: List<Uri>): SendResult = transferManager.send(uris)

        private companion object {
            /** Sharp on the width of a phone, and still read in a moment. */
            const val CARD_PX = 1080
            const val KEPT = 6
        }
    }
