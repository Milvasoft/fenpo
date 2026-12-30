package com.fenpo.android.feature.mirror

import com.fenpo.android.core.connection.openitem.PageAddress

/**
 * A browser whose page Fenpo can tell the PC.
 *
 * @property addressBars Names of the view with the address, in this and earlier versions.
 */
internal class Browser(
    val app: String,
    val addressBars: List<String>,
) {
    companion object {
        /** Chrome and what is built from it keep the name of its view. */
        private val CHROMIUM = listOf("url_bar")
        private val FIREFOX =
            listOf(
                "mozac_browser_toolbar_url_view",
                "ADDRESSBAR_URL_BOX",
                "url_bar_title",
                "mozac_browser_toolbar_edit_url_view",
            )
        private val SAMSUNG = listOf("location_bar_edit_text", "custom_tab_toolbar_url_bar_text")
        private val OPERA = listOf("url_field", "address_field")

        private val KNOWN =
            buildMap {
                listOf(
                    "com.android.chrome",
                    "com.chrome.beta",
                    "com.chrome.dev",
                    "com.chrome.canary",
                    "com.microsoft.emmx",
                    "com.brave.browser",
                    "com.vivaldi.browser",
                ).forEach { put(it, CHROMIUM) }
                listOf(
                    "org.mozilla.firefox",
                    "org.mozilla.firefox_beta",
                    "org.mozilla.fenix",
                ).forEach { put(it, FIREFOX) }
                listOf("com.sec.android.app.sbrowser", "com.sec.android.app.sbrowser.beta").forEach { put(it, SAMSUNG) }
                listOf("com.opera.browser", "com.opera.browser.beta", "com.opera.gx").forEach { put(it, OPERA) }
            }

        fun of(app: String): Browser? = KNOWN[app]?.let { Browser(app, it) }
    }
}

/** What the phone has to say about its browser. */
internal sealed interface PhonePage {
    data class Found(
        val url: String,
        val title: String,
    ) : PhonePage

    data object Nothing : PhonePage

    data object Private : PhonePage
}

/**
 * What can be seen of a browser without looking into its page.
 *
 * @property address What the address bar shows.
 * @property editing The user is typing there: it is not the page's address then.
 * @property labels Texts of the browser's own buttons and signs, without the address.
 */
internal data class BrowserScreen(
    val app: String,
    val address: String?,
    val editing: Boolean = false,
    val title: String? = null,
    val labels: List<String> = emptyList(),
) {
    /** Browsers mark their private windows with words, not in one way that all of them share. */
    private val private: Boolean get() = labels.any { PRIVATE.containsMatchIn(it) }

    /** @param privateTabs The browser says elsewhere that private tabs are open; which one is in front is not sure. */
    fun page(privateTabs: Boolean = false): PhonePage {
        if (private || privateTabs) return PhonePage.Private
        val url = address?.takeUnless { editing }?.let(PageAddress::of) ?: return PhonePage.Nothing
        return PhonePage.Found(url, title?.trim().orEmpty())
    }

    private companion object {
        /** In the languages Fenpo speaks; whole words, since "privacy" is on many buttons. */
        val PRIVATE =
            Regex(
                "(?<!\\p{L})(incognito|inprivate|private|secret mode|gizli|inkognito\\p{L}*|privat(e|er|en|es)?|" +
                    "incógnito|incógnita|privad[ao]s?|privée?s?|anonyme|in incognito|anônim[ao]s?|" +
                    "инкогнито|приватн\\p{L}*|секретн\\p{L}*)(?!\\p{L})",
                RegexOption.IGNORE_CASE,
            )
    }
}
