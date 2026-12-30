package com.fenpo.android.feature.home.widget

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.util.SizeF
import android.view.View
import android.widget.RemoteViews
import androidx.annotation.LayoutRes
import com.fenpo.android.core.connection.clipboard.ClipboardSendActivity
import com.fenpo.android.core.connection.transfer.LastFileActivity
import com.fenpo.android.core.connection.transfer.SendFileActivity
import com.fenpo.android.feature.home.R

/**
 * What the widget shows.
 *
 * @property pcName `null` before the first pairing.
 */
internal data class PcWidgetState(
    val pcName: String?,
    val connected: Boolean,
    val paused: Boolean,
)

/**
 * The widget's pictures: the PC, whether it is connected, and buttons that work without opening
 * Fenpo. The launcher picks the one that fits the size the user gave it.
 */
internal object PcWidgetViews {
    private val SMALL = SizeF(110f, 50f)
    private val MEDIUM = SizeF(250f, 50f)
    private val LARGE = SizeF(250f, 126f)

    fun responsive(
        context: Context,
        state: PcWidgetState,
    ): RemoteViews =
        RemoteViews(
            mapOf(
                SMALL to of(context, state, R.layout.widget_pc_small),
                MEDIUM to of(context, state, R.layout.widget_pc_medium),
                LARGE to of(context, state, R.layout.widget_pc_large),
            ),
        )

    fun of(
        context: Context,
        state: PcWidgetState,
        @LayoutRes layout: Int,
    ): RemoteViews =
        RemoteViews(context.packageName, layout).apply {
            setTextViewText(R.id.widget_name, state.pcName ?: context.getString(R.string.widget_label))
            val text =
                when {
                    state.pcName == null -> R.string.not_paired_title
                    state.connected -> R.string.pc_connected
                    state.paused -> R.string.paused_state
                    else -> R.string.pc_not_connected
                }
            setTextViewText(R.id.widget_state, context.getString(text))
            setImageViewResource(
                R.id.widget_dot,
                if (state.connected) R.drawable.widget_dot_on else R.drawable.widget_dot_off,
            )
            context.packageManager.getLaunchIntentForPackage(context.packageName)?.let {
                setOnClickPendingIntent(R.id.widget_header, activity(context, OPEN, it))
            }
            if (state.pcName == null && layout != R.layout.widget_pc_large) {
                // The words need the room, and the buttons could do nothing.
                val buttons = listOf(R.id.widget_send_clipboard, R.id.widget_get_clipboard, R.id.widget_send_file)
                buttons.take(if (layout == R.layout.widget_pc_small) 1 else buttons.size).forEach {
                    setViewVisibility(it, View.GONE)
                }
                return@apply
            }
            setOnClickPendingIntent(
                R.id.widget_send_clipboard,
                activity(context, SEND_CLIPBOARD, ClipboardSendActivity.intent(context)),
            )
            if (layout == R.layout.widget_pc_small) return@apply
            setOnClickPendingIntent(R.id.widget_get_clipboard, PcWidgetProvider.getClipboardIntent(context))
            setOnClickPendingIntent(
                R.id.widget_send_file,
                activity(context, SEND_FILE, SendFileActivity.intent(context)),
            )
            if (layout == R.layout.widget_pc_medium) return@apply
            setOnClickPendingIntent(
                R.id.widget_get_file,
                activity(context, GET_FILE, LastFileActivity.intent(context)),
            )
        }

    private fun activity(
        context: Context,
        code: Int,
        intent: Intent,
    ): PendingIntent = PendingIntent.getActivity(context, code, intent, PendingIntent.FLAG_IMMUTABLE)

    private const val OPEN = 100
    private const val SEND_CLIPBOARD = 101
    private const val SEND_FILE = 102
    private const val GET_FILE = 103
}
