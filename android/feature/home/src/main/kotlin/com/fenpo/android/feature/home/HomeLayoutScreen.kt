package com.fenpo.android.feature.home

import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Switch
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.data.settings.Arranged
import com.fenpo.android.core.data.settings.HomeLayout
import com.fenpo.android.core.data.settings.HomeSection
import com.fenpo.android.core.data.settings.QuickAction
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.data.settings.move
import com.fenpo.android.core.data.settings.show
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.component.animatePlacement
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject

@HiltViewModel
class HomeLayoutViewModel
    @Inject
    constructor(
        private val settingsRepository: SettingsRepository,
    ) : ViewModel() {
        /** `null` until it is read, so the screen does not show the default order for a moment. */
        val layout: StateFlow<HomeLayout?> =
            settingsRepository.settings
                .map { it.homeLayout }
                .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), null)

        fun change(change: (HomeLayout) -> HomeLayout) {
            viewModelScope.launch { settingsRepository.changeHomeLayout(change) }
        }
    }

/** Settings > Home screen with its view model. */
@Composable
fun HomeLayoutRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: HomeLayoutViewModel = hiltViewModel(),
) {
    val layout by viewModel.layout.collectAsStateWithLifecycle()
    HomeLayoutScreen(layout = layout, onBack = onBack, onChange = viewModel::change, modifier = modifier)
}

/**
 * Order and visibility of the home screen's cards and shortcuts. The design does not draw it; it
 * uses the app's sub-screen bar and rows, with buttons to move a row, so it works without dragging.
 */
@Composable
fun HomeLayoutScreen(
    layout: HomeLayout?,
    onBack: () -> Unit,
    onChange: ((HomeLayout) -> HomeLayout) -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.home_layout_title), onBack = onBack)
        if (layout == null) return@Column
        SectionLabel(stringResource(R.string.home_layout_cards))
        ArrangedRows(
            list = layout.sections,
            icon = { it.icon },
            title = { it.title },
            onMove = { item, up -> onChange { it.copy(sections = it.sections.move(item, up)) } },
            onShow = { item, shown -> onChange { it.copy(sections = it.sections.show(item, shown)) } },
        )
        // With their card hidden there is nothing to see of the shortcuts.
        AnimatedVisibility(visible = layout.sections.any { it.item == HomeSection.QUICK_ACTIONS && it.shown }) {
            Column {
                SectionLabel(stringResource(R.string.home_layout_actions))
                ArrangedRows(
                    list = layout.actions,
                    icon = QuickAction::icon,
                    title = QuickAction::title,
                    onMove = { item, up -> onChange { it.copy(actions = it.actions.move(item, up)) } },
                    onShow = { item, shown -> onChange { it.copy(actions = it.actions.show(item, shown)) } },
                )
            }
        }
        NoteBox(
            text = stringResource(R.string.home_layout_note),
            icon = FenpoIcons.Info,
            modifier = Modifier.padding(16.dp),
            emphasized = false,
        )
    }
}

@Composable
private fun <T : Enum<T>> ArrangedRows(
    list: List<Arranged<T>>,
    icon: (T) -> Int,
    title: (T) -> Int,
    onMove: (T, Boolean) -> Unit,
    onShow: (T, Boolean) -> Unit,
) {
    // With large text on a small phone the names need the icon's place.
    val roomy = with(LocalConfiguration.current) { screenWidthDp / fontScale } >= ROOMY_WIDTH
    FenpoCard(modifier = Modifier.padding(horizontal = if (roomy) 16.dp else 4.dp)) {
        list.forEachIndexed { index, (item, shown) ->
            key(item) {
                val name = stringResource(title(item))
                FenpoListRow(
                    title = name,
                    modifier = Modifier.animatePlacement(),
                    // The buttons leave little room on a small phone.
                    titleLines = 2,
                    leading = if (roomy) ({ IconTile(icon(item)) }) else null,
                    trailing = {
                        Row {
                            MoveButton(R.string.home_layout_up, name, UP, enabled = index > 0) { onMove(item, true) }
                            MoveButton(R.string.home_layout_down, name, DOWN, enabled = index < list.lastIndex) {
                                onMove(item, false)
                            }
                        }
                        Switch(
                            checked = shown,
                            onCheckedChange = { onShow(item, it) },
                            modifier = Modifier.semantics { contentDescription = name },
                        )
                    },
                )
            }
        }
    }
}

@Composable
private fun MoveButton(
    @StringRes text: Int,
    name: String,
    degrees: Float,
    enabled: Boolean,
    onClick: () -> Unit,
) {
    IconButton(onClick = onClick, modifier = Modifier.width(36.dp), enabled = enabled) {
        Icon(
            painterResource(FenpoIcons.Chevron),
            contentDescription = stringResource(text, name),
            modifier = Modifier.rotate(degrees),
        )
    }
}

@get:DrawableRes
private val HomeSection.icon: Int
    get() =
        when (this) {
            HomeSection.QUICK_ACTIONS -> FenpoIcons.Send
            HomeSection.NOTIFICATIONS -> FenpoIcons.Bell
            HomeSection.RECENT_TRANSFERS -> FenpoIcons.Arrows
        }

@get:StringRes
private val HomeSection.title: Int
    get() =
        when (this) {
            HomeSection.QUICK_ACTIONS -> R.string.home_layout_actions
            HomeSection.NOTIFICATIONS -> R.string.home_layout_notifications
            HomeSection.RECENT_TRANSFERS -> R.string.recent_transfers
        }

/** The chevron points right. */
private const val UP = -90f
private const val DOWN = 90f

/** Width in dp at normal text size from which the rows have room for their icons. */
private const val ROOMY_WIDTH = 320f
