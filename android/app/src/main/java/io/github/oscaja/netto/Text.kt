// Cifras y fechas en español, e historial de cambios.
package io.github.oscaja.netto

import java.io.File
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Locale

val spanish: Locale = Locale.forLanguageTag("es-ES")

/** En múltiplos de 1000, como los Ajustes de Android. */
fun bytes(n: Long): String = when {
    n < 1000 -> "$n B"
    n < 1_000_000 -> "${n / 1000} kB"
    n < 1_000_000_000 -> String.format(spanish, "%.1f MB", n / 1e6)
    else -> String.format(spanish, "%.1f GB", n / 1e9)
}

fun count(n: Int, one: String, many: String) = if (n == 1) "1 $one" else "$n $many"

fun date(d: LocalDate): String = d.format(DateTimeFormatter.ofPattern("d MMM yyyy", spanish))

/** Lo que Netto ha cambiado. Se guarda dentro de la aplicación y no sale de ella. */
class History(private val file: File) {
    @Synchronized fun add(text: String) {
        file.appendText(LocalDateTime.now().format(DateTimeFormatter.ofPattern("dd/MM/yyyy HH:mm")) + "\t" + text.replace('\n', ' ').replace('\t', ' ') + "\n")
    }
    @Synchronized fun read(): List<Pair<String, String>> = if (!file.exists()) emptyList()
        else file.readLines().filter { '\t' in it }.map { it.substringBefore('\t') to it.substringAfter('\t') }.reversed()
    @Synchronized fun clear() { file.delete() }
}
