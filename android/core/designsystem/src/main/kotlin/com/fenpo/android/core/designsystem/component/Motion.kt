package com.fenpo.android.core.designsystem.component

import android.annotation.SuppressLint
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.Easing
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.VectorConverter
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.interaction.InteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.Measurable
import androidx.compose.ui.layout.MeasureResult
import androidx.compose.ui.layout.MeasureScope
import androidx.compose.ui.layout.positionInParent
import androidx.compose.ui.node.CompositionLocalConsumerModifierNode
import androidx.compose.ui.node.LayoutModifierNode
import androidx.compose.ui.node.ModifierNodeElement
import androidx.compose.ui.node.currentValueOf
import androidx.compose.ui.platform.InspectorInfo
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.round
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

// All of this follows the phone's animation scale (Settings › Accessibility › Remove animations): with it
// at zero everything is in its place at once.

/** Quick at first, then slow into its place. */
val FenpoEasing: Easing = CubicBezierEasing(0.2f, 0.8f, 0.2f, 1f)

/**
 * The one time the parts of a screen come in. It begins with the first part, not with the screen: a
 * screen that still reads what it shows has none yet.
 */
@Stable
private class Entrance(
    seen: Boolean,
) {
    /** Over, or never to play: every part is where it belongs. */
    var over by mutableStateOf(seen)

    /** When the first part began, by the frame clock. */
    var beganAt: Long? by mutableStateOf(null)
}

private val LocalEntrance = staticCompositionLocalOf<Entrance?> { null }

/**
 * Lets the parts of [content] marked with [appear] come in one after the other the first time it
 * shows. Coming back to it from another screen, or turning the phone, does not play it again.
 *
 * @param played Whether the user has seen it already, for a screen that is made anew each time.
 */
@Composable
fun StaggeredEntrance(
    played: Boolean = false,
    onPlay: () -> Unit = {},
    content: @Composable () -> Unit,
) {
    var seen by rememberSaveable { mutableStateOf(played) }
    val entrance = remember { Entrance(seen) }
    val currentOnPlay by rememberUpdatedState(onPlay)
    LaunchedEffect(entrance) {
        if (entrance.over) return@LaunchedEffect
        snapshotFlow { entrance.beganAt }.first { it != null }
        // At once: leaving in the middle does not bring it back later.
        seen = true
        currentOnPlay()
        delay(ENTRANCE_MILLIS)
        entrance.over = true
    }
    CompositionLocalProvider(LocalEntrance provides entrance, content = content)
}

/**
 * Lets something grow and shrink softly with what is in it. What fills in while the screen comes in
 * takes its size at once: a second movement would look like the entrance played twice.
 */
@Composable
fun Modifier.animateSize(): Modifier = if (LocalEntrance.current?.over == false) this else this.animateContentSize()

/** The [order]th part of a screen inside [StaggeredEntrance]: it fades in and rises a little. */
fun Modifier.appear(order: Int): Modifier = this then AppearElement(order)

private data class AppearElement(
    private val order: Int,
) : ModifierNodeElement<AppearNode>() {
    override fun create() = AppearNode(order)

    override fun update(node: AppearNode) {
        node.order = order
    }

    override fun InspectorInfo.inspectableProperties() {
        name = "appear"
        properties["order"] = order
    }
}

private class AppearNode(
    var order: Int,
) : Modifier.Node(),
    LayoutModifierNode,
    CompositionLocalConsumerModifierNode {
    private val progress = Animatable(1f)
    private var waiting by mutableStateOf(false)

    // Once is what is meant: a part comes in when it is put on the screen, never again.
    @SuppressLint("SuspiciousCompositionLocalModifierRead")
    override fun onAttach() {
        val entrance = currentValueOf(LocalEntrance)
        if (entrance == null || entrance.over) return
        waiting = true
        coroutineScope.launch {
            val late =
                withFrameNanos { now ->
                    val beganAt = entrance.beganAt ?: now.also { entrance.beganAt = it }
                    (now - beganAt) / NANOS_PER_MILLI
                }
            // The others are in their places: one more to come in would look like a second entrance.
            if (late > JOIN_MILLIS) {
                waiting = false
                progress.snapTo(1f)
                return@launch
            }
            progress.snapTo(0f)
            waiting = false
            progress.animateTo(
                targetValue = 1f,
                animationSpec =
                    tween(
                        durationMillis = APPEAR_MILLIS,
                        delayMillis = (order.coerceAtMost(MAX_ORDER) * STEP_MILLIS - late.toInt()).coerceAtLeast(0),
                        easing = FenpoEasing,
                    ),
            )
        }
    }

    override fun onReset() {
        waiting = false
    }

    override fun MeasureScope.measure(
        measurable: Measurable,
        constraints: Constraints,
    ): MeasureResult {
        val placeable = measurable.measure(constraints)
        return layout(placeable.width, placeable.height) {
            placeable.placeWithLayer(0, 0) {
                val value = progress.value
                val done = if (waiting) 0f else value
                alpha = done
                translationY = (1f - done) * RISE.toPx()
            }
        }
    }
}

/**
 * Moves to a new place among its siblings instead of jumping there. Not while the screen comes in:
 * what fills in then would look like a second entrance.
 */
fun Modifier.animatePlacement(): Modifier = this then PlacementElement

private data object PlacementElement : ModifierNodeElement<PlacementNode>() {
    override fun create() = PlacementNode()

    override fun update(node: PlacementNode) = Unit

    override fun InspectorInfo.inspectableProperties() {
        name = "animatePlacement"
    }
}

private class PlacementNode :
    Modifier.Node(),
    LayoutModifierNode,
    CompositionLocalConsumerModifierNode {
    private val shift = Animatable(IntOffset.Zero, IntOffset.VectorConverter)
    private var place: IntOffset? = null

    // Where it is drawn until the animation has taken over, so the new place never flashes.
    private var start: IntOffset? = null

    override fun MeasureScope.measure(
        measurable: Measurable,
        constraints: Constraints,
    ): MeasureResult {
        val placeable = measurable.measure(constraints)
        return layout(placeable.width, placeable.height) {
            coordinates?.positionInParent()?.round()?.let(::moveTo)
            // Read even with a start: only what was read places it again later.
            val value = shift.value
            placeable.place(start ?: value)
        }
    }

    override fun onReset() {
        place = null
        start = null
    }

    private fun moveTo(now: IntOffset) {
        val before = place
        place = now
        if (before == null || before == now || currentValueOf(LocalEntrance)?.over == false) return
        val from = (start ?: shift.value) + before - now
        start = from
        coroutineScope.launch {
            shift.snapTo(from)
            start = null
            shift.animateTo(IntOffset.Zero, spring(Spring.DampingRatioLowBouncy, Spring.StiffnessMediumLow))
        }
    }
}

/** How large something is drawn while a finger is on it: it gives way a little and springs back. */
@Composable
internal fun pressScale(interactions: InteractionSource): State<Float> {
    val pressed by interactions.collectIsPressedAsState()
    return animateFloatAsState(
        targetValue = if (pressed) PRESSED else 1f,
        animationSpec = spring(Spring.DampingRatioMediumBouncy, Spring.StiffnessMedium),
        label = "press",
    )
}

private const val PRESSED = 0.97f
private const val APPEAR_MILLIS = 380
private const val STEP_MILLIS = 45

/** Parts further down come in together: nobody waits for the end of a long page. */
private const val MAX_ORDER = 7
private const val ENTRANCE_MILLIS = 1200L

/** How long after the first part another one still belongs to the entrance. */
private const val JOIN_MILLIS = 300L
private const val NANOS_PER_MILLI = 1_000_000L
private val RISE = 18.dp
