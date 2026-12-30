package com.fenpo.android.core.connection

import android.app.Notification
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import android.net.Uri
import androidx.core.app.NotificationCompat
import androidx.core.app.Person
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.notifications.NotificationPictures
import kotlinx.coroutines.runBlocking
import okio.ByteString
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.GraphicsMode
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import kotlin.random.Random
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class NotificationPicturesTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val pictures = NotificationPictures(context)

    private fun builder() = NotificationCompat.Builder(context, "c").setSmallIcon(android.R.drawable.ic_dialog_info)

    private fun bitmap(
        width: Int,
        height: Int,
    ) = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)

    private fun of(notification: Notification) = runBlocking { pictures.of(notification) }

    private fun ByteString.measures() =
        BitmapFactory.decodeByteArray(toByteArray(), 0, size).let {
            it.width to
                it.height
        }

    @Test
    fun sendsTheBigPictureSmaller() {
        val style = NotificationCompat.BigPictureStyle().bigPicture(bitmap(1440, 900).apply { eraseColor(Color.RED) })
        val picture = of(builder().setStyle(style).build())
        assertEquals(720 to 450, picture.measures())
        assertEquals(picture, of(builder().setStyle(style).build()), "The same picture gives the same bytes")
        assertEquals(ByteString.EMPTY, of(builder().setContentText("x").build()))
    }

    @Test
    fun takesTheNewestPictureOfAConversation() {
        val png = ByteArrayOutputStream().also { bitmap(300, 100).compress(Bitmap.CompressFormat.PNG, 100, it) }
        val newest = Uri.parse("content://com.chat.files/2")
        shadowOf(context.contentResolver)
            .registerInputStreamSupplier(newest) { ByteArrayInputStream(png.toByteArray()) }
        val mert = Person.Builder().setName("Mert").build()

        fun picture(uri: Uri) = NotificationCompat.MessagingStyle.Message("Photo", 1, mert).setData("image/png", uri)
        val style =
            NotificationCompat
                .MessagingStyle(Person.Builder().setName("Ben").build())
                .addMessage(picture(Uri.parse("content://com.chat.files/1")))
                .addMessage(picture(newest))
        val notification = builder().setStyle(style).build()
        assertEquals(newest, NotificationPictures.messagePicture(notification))
        assertEquals(300 to 100, of(notification).measures())

        style.addMessage("Nasıl?", 3, mert)
        assertEquals(ByteString.EMPTY, of(builder().setStyle(style).build()), "Not again with the text after it")
    }

    @Test
    fun doesNotReadFenposOwnFilesOrPaths() {
        val mert = Person.Builder().setName("Mert").build()
        val own =
            listOf(
                "content://${context.packageName}.files/a",
                "content://0@${context.packageName}.files/a",
                "file:///a",
            )
        for (address in own) {
            val uri = Uri.parse(address)
            var read = false
            shadowOf(context.contentResolver).registerInputStreamSupplier(uri) {
                read = true
                ByteArrayInputStream(ByteArray(0))
            }
            val message = NotificationCompat.MessagingStyle.Message("Photo", 1, mert).setData("image/png", uri)
            val style = NotificationCompat.MessagingStyle(mert).addMessage(message)
            assertEquals(ByteString.EMPTY, of(builder().setStyle(style).build()))
            assertEquals(false, read, address)
        }
    }

    @Test
    fun staysUnderTheLimit() {
        val noise = bitmap(720, 720)
        val random = Random(1)
        noise.setPixels(IntArray(720 * 720) { random.nextInt() or (0xFF shl 24) }, 0, 720, 0, 0, 720, 720)
        val jpeg = NotificationPictures.jpeg(noise)
        assertTrue(jpeg == null || jpeg.size <= NotificationPictures.MAX_BYTES)
        assertEquals(720 to 1, NotificationPictures.fit(7200, 3))
        assertEquals(10 to 20, NotificationPictures.fit(10, 20))
        assertNull(NotificationPictures.fit(0, 5))
    }
}
