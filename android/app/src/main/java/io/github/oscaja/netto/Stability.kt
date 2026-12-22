// Estabilidad de la conexión y cobertura: cálculos y conclusiones. Los umbrales son los mismos que en Netto para Windows.
package io.github.oscaja.netto

import kotlin.math.abs

/** Milisegundos que han tardado en responder el router e internet en un segundo. null si no han respondido. */
class Beat(val router: Double?, val internet: Double?)

enum class Level(val label: String) { GOOD("Buena"), FAIR("Regular"), BAD("Mala") }

class PingStats(val latency: Double?, val variation: Double, val loss: Double, val cuts: Int, val level: Level)

class Verdict(val title: String, val detail: String, val good: Boolean, val router: PingStats, val internet: PingStats)

object Stability {
    const val ENOUGH = 20
    private const val CUT = 3

    private fun runs(list: List<Boolean>): Int {
        var cuts = 0; var run = 0
        for (failed in list) { run = if (failed) run + 1 else 0; if (run == CUT) cuts++ }
        return cuts
    }

    private fun level(value: Double, good: Double, fair: Double) = if (value <= good) Level.GOOD else if (value <= fair) Level.FAIR else Level.BAD

    /** limits: latencia buena y regular, y variación buena y regular. */
    private fun stats(values: List<Double?>, limits: List<Double>): PingStats {
        val ok = values.filterNotNull()
        val sorted = ok.sorted()
        val latency = if (ok.isEmpty()) null else if (ok.size % 2 == 1) sorted[ok.size / 2] else (sorted[ok.size / 2 - 1] + sorted[ok.size / 2]) / 2
        val steps = values.zipWithNext().mapNotNull { (a, b) -> if (a == null || b == null) null else abs(a - b) }
        val variation = if (steps.isEmpty()) 0.0 else steps.average()
        val loss = if (values.isEmpty()) 0.0 else (values.size - ok.size) * 100.0 / values.size
        val cuts = runs(values.map { it == null })
        val worst = maxOf(level(loss, 1.0, 3.0), if (cuts > 0) Level.BAD else Level.GOOD, if (latency == null) Level.BAD else level(latency, limits[0], limits[1]), level(variation, limits[2], limits[3]))
        return PingStats(latency, variation, loss, cuts, worst)
    }

    private const val AGAIN = " Repite la medición sin descargas ni vídeos en marcha, porque también suben la latencia."

    /** null si aún no hay medidas suficientes. mobile: con datos móviles no hay router que medir. */
    fun judge(beats: List<Beat>, mobile: Boolean = false, cable: Boolean = false): Verdict? {
        if (beats.size < ENOUGH) return null
        val r = stats(beats.map { it.router }, listOf(20.0, 50.0, 15.0, 30.0))
        val i = stats(beats.map { it.internet }, listOf(60.0, 150.0, 20.0, 50.0))
        val bad = i.level == Level.BAD
        val link = if (cable) "tu cable o tu router" else "tu wifi"
        fun no(title: String, detail: String) = Verdict(title, detail + AGAIN, false, r, i)
        if (i.level == Level.GOOD) return Verdict("Conexión estable", "Internet responde rápido y sin cortes.", true, r, i)
        if (mobile) return no(if (bad) "Fallan tus datos móviles" else "Tus datos móviles van justos", "Puede ser la cobertura o tu operador. Prueba en otro sitio.")
        if (r.latency == null && i.latency == null) return Verdict("Sin conexión", "No han respondido ni el router ni internet. Reinicia el router y revisa ${if (cable) "el cable" else "el wifi"}.", false, r, i)
        if (r.latency == null) return no("No se sabe dónde falla", "Internet va mal, pero tu router no responde a la medición y no se puede saber si es él o tu operador.")
        if (r.level == Level.GOOD) return no(if (bad) "Falla tu operador" else "Tu operador va justo", "Tu router responde bien y el problema está más allá. Si se repite, llama a tu operador con estos datos.")
        val beyond = beats.map { it.internet == null && it.router != null }
        if (beyond.count { it } * 100.0 / beats.size > 3 || runs(beyond) > 0) return no("Fallan $link y tu operador", "El router responde mal y, además, hay momentos en que él responde e internet no.")
        return no(if (bad) "Falla $link" else if (cable) "Tu cable o tu router van justos" else "Tu wifi va justo",
            if (cable) "El problema está entre este equipo y el router. Prueba con otro cable y reinicia el router." else "El problema está entre el móvil y el router. Acércate a él y mira en Analizador wifi si conviene otro canal.")
    }
}

/** La señal medida en un sitio de la casa. */
class Spot(val place: String, val dbm: Int, val band: String, val time: Long)

object Coverage {
    fun median(values: List<Int>) = values.sorted()[(values.size - 1) / 2]

    fun summary(spots: List<Spot>): String {
        if (spots.isEmpty()) return "Aún no has medido ningún sitio."
        val weak = spots.filter { Wifi.level(it.dbm) == "Débil" }.sortedBy { it.dbm }
        if (weak.isEmpty()) return if (spots.size == 1) "De momento, la señal llega bien. Mide más sitios para comparar." else if (spots.all { Wifi.level(it.dbm) == "Buena" }) "La señal llega bien a todos los sitios medidos." else "La señal llega a todos los sitios medidos, aunque en alguno es solo normal."
        val best = spots.filter { Wifi.level(it.dbm) != "Débil" }.minByOrNull { it.dbm }
        return "Llega mal a: ${weak.joinToString { it.place }}. " + (if (weak.any { it.band.startsWith("5") || it.band.startsWith("6") }) "Allí prueba la red de 2,4 GHz, que llega más lejos. " else "") +
            if (best == null) "Acerca el router o cámbialo a un sitio alto y despejado." else "Cambia el router de sitio o pon un repetidor donde aún llegue, por ejemplo en ${best.place}."
    }
}
