package io.github.vignesh150606.bluespeaker.engine

import java.nio.ByteBuffer

/** What the laptop's player says it plays. [cover] is a JPEG. A new one is a new object, so compare it with ===. */
class Song(val title: String, val artist: String, val cover: ByteArray?)

/**
 * Fetches the song in pieces, because a cover is far too big for one packet. The phone asks for
 * every piece, so a lost one is simply asked for again, and few are ever on their way at once.
 */
class SongFetch(private val ask: (ByteArray) -> Unit, private val tell: (Song?) -> Unit) {
    private var number = 0
    private var pieces = arrayOfNulls<ByteArray>(1) // the first one says how many there are
    private var asked = emptyList<Int>()
    private var askAgainAt = 0L
    private var told: Song? = null

    /** The laptop said which song it is, or 0 for none. */
    fun announced(song: Int) {
        if (song == number) return
        number = song
        pieces = arrayOfNulls(1)
        asked = emptyList()
        if (song == 0 && told != null) {
            told = null
            tell(null)
        }
    }

    /** Call often. Asks for what is missing. */
    fun work(nowMs: Long) {
        if (number == 0) return
        if (asked.any { pieces[it] == null } && nowMs < askAgainAt) return
        asked = pieces.indices.filter { pieces[it] == null }.take(AT_ONCE)
        if (asked.isEmpty()) return
        askAgainAt = nowMs + PATIENCE_MS
        ask(byteArrayOf(number.toByte()) + asked.map { it.toByte() })
    }

    /** A piece came in: song number, piece number, how many there are, contents. */
    fun piece(body: ByteArray) {
        if (body.size < 3 || body[0].toInt() and 0xff != number || number == 0) return
        val index = body[1].toInt() and 0xff
        val count = body[2].toInt() and 0xff
        if (index >= count) return
        if (pieces.size != count) {
            if (index != 0) return
            pieces = arrayOfNulls(count)
        }
        if (pieces[index] != null) return
        pieces[index] = body.copyOfRange(3, body.size)
        if (index == 0 || pieces.all { it != null }) show()
    }

    private fun show() {
        val first = ByteBuffer.wrap(pieces[0]!!)
        val title = text(first) ?: return
        val artist = text(first) ?: return
        val same = told?.takeIf { it.title == title && it.artist == artist }
        val cover = if (pieces.any { it == null }) {
            same?.cover // the old cover, until the better one is here
        } else {
            ByteArray(first.remaining() + pieces.drop(1).sumOf { it!!.size }).also {
                val all = ByteBuffer.wrap(it).put(first)
                for (piece in pieces.drop(1)) all.put(piece!!)
            }.takeIf { it.isNotEmpty() }
        }
        if (same != null && same.cover === cover) return
        told = Song(title, artist, cover)
        tell(told)
    }

    private fun text(from: ByteBuffer): String? {
        if (from.remaining() < 2) return null
        val size = from.short.toInt() and 0xffff
        if (size > from.remaining()) return null
        return String(ByteArray(size).also { from.get(it) }).filterNot { it.isISOControl() }.trim()
    }

    private companion object {
        const val AT_ONCE = 8
        const val PATIENCE_MS = 150
    }
}
