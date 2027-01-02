// Red y test de velocidad.
package io.github.oscaja.netto

import android.view.Gravity
import android.view.View
import android.widget.LinearLayout
import android.widget.TextView
import java.util.concurrent.CancellationException

class NetworkPage(a: MainActivity) : Page(a, "Red") {
    private lateinit var down: TextView
    private lateinit var up: TextView
    private lateinit var latency: TextView
    private lateinit var status: TextView
    private lateinit var start: TextView
    private lateinit var refresh: TextView
    private lateinit var steps: LinearLayout
    private var test: Cancel? = null
    private var checked = false
    private var checking = false

    override fun build(): View {
        fun number() = ui.text("–", 26f, bold = true).apply { gravity = Gravity.CENTER }
        fun cell(v: TextView, label: String) = ui.column(v, ui.hint(label).apply { gravity = Gravity.CENTER })
        down = number(); up = number(); latency = number()
        status = ui.hint("Usa servidores públicos de LibreSpeed y puede gastar hasta 600 MB. Con datos móviles se limita a unos 100 MB.")
        start = ui.button("Medir velocidad", true, ::toggle)
        refresh = ui.button("Volver a comprobar", false, ::check)
        steps = ui.column()
        val numbers = LinearLayout(a).apply {
            for (c in listOf(cell(down, "Bajada, Mbps"), cell(up, "Subida, Mbps"), cell(latency, "Latencia, ms"))) addView(c, LinearLayout.LayoutParams(0, WRAP, 1f))
        }
        return ui.scroll(ui.column(ui.card(ui.column(ui.text("Test de velocidad", 17f, bold = true), numbers, status, start, gap = 12)),
            ui.tool(R.drawable.ic_network, R.color.fillTeal, R.color.primary, "Analizador wifi", "Redes cercanas, canales y señal") { a.open("Analizador wifi") },
            ui.tool(R.drawable.ic_devices, R.color.fillBlue, R.color.blue, "Dispositivos conectados", "Qué equipos hay en tu red y cuáles son nuevos") { a.open("Dispositivos conectados") },
            ui.tool(R.drawable.ic_check, R.color.fillGreen, R.color.green, "Estabilidad de la conexión", "Cortes y retrasos: si falla tu wifi o tu operador") { a.open("Estabilidad de la conexión") },
            ui.tool(R.drawable.ic_home, R.color.fillAmber, R.color.amber, "Cobertura por habitaciones", "Dónde llega mal la señal en tu casa") { a.open("Cobertura por habitaciones") }, steps, refresh, gap = 12))
    }

    override fun shown() { if (!checked) check() }

    private fun check() {
        if (checking || test != null) return
        checking = true; checked = true
        ui.enable(refresh, false); ui.enable(start, false)
        steps.removeAllViews(); steps.addView(ui.hint("Comprobando la red…"))
        fun end() { checking = false; ui.enable(refresh, true); ui.enable(start, true); steps.removeAllViews() }
        a.work(cancel, { a.device.network() }, { end(); steps.addView(ui.hint("No se ha podido comprobar: $it")) }) { rows ->
            end()
            for (r in rows) steps.addView(ui.info(r, null), LinearLayout.LayoutParams(FILL, WRAP).apply { bottomMargin = ui.dp(8) })
        }
    }

    private fun toggle() {
        test?.let { it.cancel(); return }
        if (a.device.metered()) a.confirm("¿Medir con datos limitados?", "Android trata esta conexión como de uso medido. El test puede gastar unos 100 MB de tu tarifa.", "Medir") { run(Speed.MAX_METERED) }
        else run(Speed.MAX)
    }

    private fun run(max: Long) {
        val mine = Cancel()
        test = mine
        start.text = "Detener"
        ui.enable(refresh, false)
        for (v in listOf(down, up, latency)) v.text = "–"
        status.text = "Buscando los servidores más cercanos…"
        fun ui(action: () -> Unit) = a.runOnUiThread { if (test === mine && !mine.cancelled && !cancel.cancelled) action() }
        a.work(cancel, {
            // Salir de la página también detiene el test.
            val guard = Thread { while (!mine.cancelled) { if (cancel.cancelled) mine.cancel(); Thread.sleep(200) } }.apply { isDaemon = true; start() }
            try {
                val servers = Speed.choose(mine)
                ui { latency.text = "${servers[0].latency}"; status.text = "Midiendo la bajada…" }
                val d = Speed.measure(servers, false, max, mine) { s -> ui { down.text = Speed.text(s) } }
                ui { status.text = "Midiendo la subida…"; down.text = Speed.text(d) }
                val u = Speed.measure(servers, true, max, mine) { s -> ui { up.text = Speed.text(s) } }
                Triple(d, u, servers.size)
            } catch (_: CancellationException) { null } finally { mine.cancel(); guard.join() }
        }, { finish(); status.text = "No se ha podido medir: $it"; clear() }) { r ->
            finish()
            if (r == null) { clear(); status.text = "Detenido." }
            else { down.text = Speed.text(r.first); up.text = Speed.text(r.second); status.text = Speed.describe(r.first, r.second) + " Medido con ${count(r.third, "servidor.", "servidores a la vez.")}" }
        }
    }

    private fun clear() { for (v in listOf(down, up, latency)) v.text = "–" }
    private fun finish() { test = null; start.text = "Medir velocidad"; ui.enable(refresh, true) }
}
