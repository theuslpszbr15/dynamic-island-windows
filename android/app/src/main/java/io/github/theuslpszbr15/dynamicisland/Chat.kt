package io.github.theuslpszbr15.dynamicisland

import java.text.Normalizer

/** Searching the Jarvis conversation: case and accents don't matter ("RECEITA" finds "receita", "musica" finds "música"). */
object Chat {
    private val marks = Regex("\\p{Mn}+")

    fun fold(text: String): String = marks.replace(Normalizer.normalize(text, Normalizer.Form.NFD), "").lowercase()
}
