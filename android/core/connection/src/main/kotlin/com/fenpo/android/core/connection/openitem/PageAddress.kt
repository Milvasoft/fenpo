package com.fenpo.android.core.connection.openitem

import java.net.URI
import java.net.URLDecoder

/** Addresses of web pages as browsers show them, and with the place in a video in them. Pure. */
object PageAddress {
    private val SCHEME = Regex("""^([a-z][a-z0-9+.-]*):(?=//|[^0-9])""", RegexOption.IGNORE_CASE)
    private val HOST =
        Regex("""^[\p{L}\p{N}]([\p{L}\p{N}-]*[\p{L}\p{N}])?(\.[\p{L}\p{N}]([\p{L}\p{N}-]*[\p{L}\p{N}])?)+$""")
    private val NUMBERS = Regex("""^\d{1,3}(\.\d{1,3}){3}$""")
    private val YOUTUBE = setOf("youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com")

    /** Marks of the writing direction that browsers put around an address. */
    private val DIRECTION = Regex("[\u200e\u200f\u202a-\u202e\u2066-\u2069]")

    /** Below this a video might as well begin at its start. */
    private const val WORTH_GOING_TO = 5_000L

    /**
     * The address a browser means by what its address bar shows, which leaves the scheme out: with it, or `null`
     * for a search, a page of the browser itself, a shortened address and one that leads nowhere on another device.
     */
    fun of(shown: String): String? {
        val text = shown.replace(DIRECTION, "").trim()
        if (text.isEmpty() || text.any { it.isWhitespace() } || "…" in text) return null
        val scheme =
            SCHEME
                .find(text)
                ?.groupValues
                ?.get(1)
                ?.lowercase()
        if (scheme != null && scheme != "http" && scheme != "https") return null
        if (scheme != null && !text.startsWith("$scheme://", ignoreCase = true)) return null
        val rest = if (scheme != null) text.substring(scheme.length + "://".length) else text
        val authority = rest.takeWhile { it !in "/?#" }
        if ('@' in authority) return null
        val host = authority.substringBefore(':')
        val port = authority.substringAfter(':', "0")
        if (!HOST.matches(host) || port.toIntOrNull() !in 0..65_535) return null
        if (host.startsWith("127.") || host.endsWith(".localhost", ignoreCase = true)) return null
        // A router or a server at home seldom has the certificate https needs.
        val plain = NUMBERS.matches(host) || host.endsWith(".local", ignoreCase = true)
        return "${scheme ?: if (plain) "http" else "https"}://$rest"
    }

    /** [url] so that its video goes on at [positionMs], where the site has a way to say it; else as it is. */
    fun at(
        url: String,
        positionMs: Long,
    ): String {
        if (positionMs < WORTH_GOING_TO) return url
        val seconds = positionMs / 1000
        val uri = runCatching { URI(url) }.getOrNull() ?: return url
        val host = uri.host?.lowercase() ?: return url
        val path = uri.path.orEmpty()
        return when {
            host in YOUTUBE && path == "/watch" && parameter(uri, "v") != null -> {
                withParameter(url, "t", "${seconds}s")
            }

            host == "youtu.be" && path.length > 1 -> {
                withParameter(url, "t", "${seconds}s")
            }

            (host == "vimeo.com" || host == "www.vimeo.com") && path.any { it.isDigit() } -> {
                url.substringBefore('#') + "#t=${seconds}s"
            }

            else -> {
                url
            }
        }
    }

    private fun parameter(
        uri: URI,
        name: String,
    ): String? =
        uri.rawQuery
            ?.split('&')
            ?.firstOrNull { it.substringBefore('=') == name }
            ?.let { runCatching { URLDecoder.decode(it.substringAfter('=', ""), "UTF-8") }.getOrNull() }
            ?.takeIf { it.isNotEmpty() }

    private fun withParameter(
        url: String,
        name: String,
        value: String,
    ): String {
        val fragment = url.substringAfter('#', "").let { if (it.isEmpty()) "" else "#$it" }
        val base = url.substringBefore('#')
        val others =
            base
                .substringAfter('?', "")
                .split('&')
                .filter { it.isNotEmpty() && it.substringBefore('=') != name }
        return base.substringBefore('?') + "?" + (others + "$name=$value").joinToString("&") + fragment
    }

    /** Whether the page called [page] plays what its player calls [playing]: "Song - YouTube" plays "Song". */
    fun plays(
        page: String,
        playing: String,
    ): Boolean {
        val short = playing.trim()
        return short.length >= SHORTEST_TITLE && page.contains(short, ignoreCase = true)
    }

    private const val SHORTEST_TITLE = 3
}
