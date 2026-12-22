// La dirección física (MAC) de los equipos de la red. Android no se la da a las aplicaciones: solo se puede leer con Shizuku, si el usuario lo activa.
package io.github.oscaja.netto

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.ServiceConnection
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Binder
import android.os.Build
import android.os.IBinder
import android.os.Parcel
import android.provider.Settings
import android.view.View
import android.widget.LinearLayout
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.zip.GZIPInputStream
import kotlin.system.exitProcess
import rikka.shizuku.Shizuku

/**
 * Lo único que Netto ejecuta con el permiso de Shizuku, en un proceso aparte: leer qué MAC tiene cada IP.
 * No recibe ningún dato de fuera, así que no puede hacer otra cosa.
 */
class NeighborService : Binder() {
    init { attachInterface(null, NAME) }

    override fun onTransact(code: Int, data: Parcel, reply: Parcel?, flags: Int): Boolean = when (code) {
        READ -> {
            data.enforceInterface(NAME)
            val p = ProcessBuilder("/system/bin/ip", "-4", "neigh", "show").redirectErrorStream(true).start()
            val text = p.inputStream.bufferedReader().use { it.readText() }
            p.waitFor()
            reply?.writeString(text)
            true
        }
        DESTROY -> exitProcess(0)
        else -> super.onTransact(code, data, reply, flags)
    }

    companion object {
        const val NAME = "io.github.oscaja.netto.NeighborService"
        const val READ = 1
        const val DESTROY = 16777115 // lo fija Shizuku para cerrar el proceso
    }
}

class MacReader(private val c: Context) {
    enum class State { MISSING, STOPPED, OLD, ASK, DENIED, READY }

    private val settings = c.getSharedPreferences("ajustes", Context.MODE_PRIVATE)
    /** Apagado mientras el usuario no lo pida. */
    var wanted: Boolean
        get() = settings.getBoolean("mac", false)
        set(on) = settings.edit().putBoolean("mac", on).apply()
    /** true si Shizuku ya ha funcionado aquí alguna vez: entonces no hace falta volver a vincularlo. */
    val paired get() = settings.getBoolean("shizuku", false)

    fun app(): Intent? = c.packageManager.getLaunchIntentForPackage(SHIZUKU)

    fun state(): State = try {
        when {
            !Shizuku.pingBinder() -> if (installed()) State.STOPPED else State.MISSING
            Shizuku.isPreV11() -> State.OLD
            Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED -> { if (!paired) settings.edit().putBoolean("shizuku", true).apply(); State.READY }
            Shizuku.shouldShowRequestPermissionRationale() -> State.DENIED
            else -> State.ASK
        }
    } catch (_: RuntimeException) { State.STOPPED } // se ha parado mientras se le preguntaba

    private fun installed() = try { c.packageManager.getPackageInfo(SHIZUKU, 0); true } catch (_: PackageManager.NameNotFoundException) { false }

    /** La tabla de vecinos del sistema, o null si Shizuku no contesta. Tarda: no llamar desde la pantalla. */
    fun read(): String? {
        if (state() != State.READY) return null
        val answer = LinkedBlockingQueue<IBinder>()
        val link = object : ServiceConnection {
            override fun onServiceConnected(name: ComponentName?, service: IBinder?) { service?.let(answer::offer) }
            override fun onServiceDisconnected(name: ComponentName?) {}
        }
        val args = Shizuku.UserServiceArgs(ComponentName(c.packageName, NeighborService::class.java.name)).daemon(false).tag("mac").processNameSuffix("mac")
            .version(c.packageManager.getPackageInfo(c.packageName, 0).let { @Suppress("DEPRECATION") it.versionCode })
        return try {
            Shizuku.bindUserService(args, link)
            val service = answer.poll(10, TimeUnit.SECONDS) ?: return null
            val data = Parcel.obtain(); val reply = Parcel.obtain()
            try {
                data.writeInterfaceToken(NeighborService.NAME)
                if (service.transact(NeighborService.READ, data, reply, 0)) reply.readString() else null
            } finally { data.recycle(); reply.recycle() }
        } catch (_: RuntimeException) { null } catch (_: android.os.RemoteException) { null }
        finally { try { Shizuku.unbindUserService(args, link, true) } catch (_: RuntimeException) { } }
    }

    fun makers(macs: Collection<String>): Map<String, String> =
        c.assets.open("fabricantes.bin").use { file -> GZIPInputStream(file).bufferedReader().useLines { Lan.makers(it, macs) } }

    companion object { const val SHIZUKU = "moe.shizuku.privileged.api" }
}

/** Guía para activar Shizuku. Cada paso se marca solo cuando Netto puede comprobarlo. */
class MacPage(a: MainActivity) : Page(a, "MAC de los dispositivos") {
    private val reader = MacReader(a.applicationContext)
    private lateinit var body: LinearLayout
    private val started = Shizuku.OnBinderReceivedListener { a.runOnUiThread(::refresh) }
    private val stopped = Shizuku.OnBinderDeadListener { a.runOnUiThread(::refresh) }
    private val answered = Shizuku.OnRequestPermissionResultListener { _, _ -> a.runOnUiThread(::refresh) }

    override fun build(): View { body = ui.column(); return ui.scroll(body) }

    override fun shown() {
        refresh()
        Shizuku.addBinderReceivedListener(started); Shizuku.addBinderDeadListener(stopped); Shizuku.addRequestPermissionResultListener(answered)
    }

    override fun hidden() {
        Shizuku.removeBinderReceivedListener(started); Shizuku.removeBinderDeadListener(stopped); Shizuku.removeRequestPermissionResultListener(answered)
    }

    private fun web(address: String) = a.launch(Intent(Intent.ACTION_VIEW, Uri.parse(address)))
    private fun shizuku() { reader.app()?.let(a::launch) ?: a.toast("Shizuku no está instalado.") }

    private fun allow() {
        reader.wanted = true
        if (reader.state() == MacReader.State.ASK) try { Shizuku.requestPermission(1) } catch (_: RuntimeException) { a.toast("Shizuku se ha parado. Vuelve a iniciarlo.") }
        refresh()
    }

    private fun refresh() {
        val state = reader.state()
        val ready = state == MacReader.State.READY
        val running = ready || state == MacReader.State.ASK || state == MacReader.State.DENIED
        body.removeAllViews()
        fun add(v: View) = body.addView(v, LinearLayout.LayoutParams(FILL, WRAP).apply { if (body.childCount > 0) topMargin = ui.dp(12) })

        val (title, detail) = when {
            ready && reader.wanted -> "Activado" to "La próxima búsqueda de dispositivos mostrará su MAC."
            ready -> "Desactivado" to "Todo está listo. Solo falta activarlo."
            state == MacReader.State.MISSING -> "Falta instalar Shizuku" to "Sigue los pasos en orden. La primera vez se tarda unos minutos."
            state == MacReader.State.STOPPED -> "Shizuku está parado" to if (reader.paired) "Hay que iniciarlo otra vez después de reiniciar el móvil." else "Sigue los pasos que faltan."
            state == MacReader.State.OLD -> "Shizuku es muy antiguo" to "Actualízalo y vuelve aquí."
            state == MacReader.State.DENIED -> "Netto no está autorizado" to "Rechazaste el permiso. Abre Shizuku, toca administrar aplicaciones autorizadas y activa Netto."
            else -> "Falta autorizar a Netto" to "Shizuku te preguntará si das permiso a Netto. Toca Permitir siempre."
        }
        val card = ui.column(ui.text(title, 19f, if (ready && reader.wanted) R.color.green else R.color.ink, true), ui.hint(detail), gap = 6)
        fun action(label: String, primary: Boolean, click: () -> Unit) = card.addView(ui.button(label, primary, click), LinearLayout.LayoutParams(FILL, WRAP).apply { topMargin = ui.dp(10) })
        if (ready && !reader.wanted) action("Activar", true, ::allow)
        if (state == MacReader.State.ASK) action("Autorizar a Netto", true, ::allow)
        if (state == MacReader.State.DENIED || state == MacReader.State.STOPPED && reader.paired) action("Abrir Shizuku", true, ::shizuku)
        if (reader.wanted) action("Desactivar", false) { reader.wanted = false; refresh() }

        add(ui.hint("Android no deja que las aplicaciones vean la dirección física (MAC) de otros equipos. Shizuku, una aplicación gratuita y de código abierto ajena a Netto, puede darle ese permiso sin modificar el móvil. Es opcional: sin él, la búsqueda funciona igual, pero sin MAC."))
        add(ui.card(card))
        add(ui.card(ui.column(ui.text("Antes de activarlo", 17f, bold = true),
            ui.hint("Shizuku da a las aplicaciones que autorices casi el mismo acceso que un ordenador conectado por USB. No autorices ninguna que no conozcas."),
            ui.hint("Netto lo usa solo para leer qué MAC tiene cada dirección de tu red, y solo cuando buscas dispositivos. Las MAC se quedan en este móvil."),
            ui.hint("Hay que activar las opciones de desarrollador. Algunas aplicaciones de bancos no funcionan con ellas, y la sección Seguridad de Netto avisará de la depuración USB."), gap = 8)))

        var number = 0
        fun step(name: String, done: Boolean, text: String, vararg buttons: Pair<String, () -> Unit>) {
            number++
            val head = ui.text("$number. $name", 17f, bold = true)
            val v = if (done) ui.row(head, ui.text("Hecho", 14f, R.color.green, true)) else ui.column(head, ui.hint(text), *buttons.map { (label, click) -> ui.button(label, click = click) }.toTypedArray(), gap = 8)
            add(ui.card(v))
        }
        step("Instala Shizuku", state != MacReader.State.MISSING && state != MacReader.State.OLD, "Descárgalo de Google Play o de su página oficial.",
            "Ver en Google Play" to { web("https://play.google.com/store/apps/details?id=${MacReader.SHIZUKU}") }, "Página oficial" to { web("https://shizuku.rikka.app/download/") })
        if (Build.VERSION.SDK_INT >= 30) {
            step("Activa las opciones de desarrollador", running || Settings.Global.getInt(a.contentResolver, Settings.Global.DEVELOPMENT_SETTINGS_ENABLED, 0) == 1,
                "En la información del teléfono, toca siete veces seguidas Número de compilación. En algunos móviles está dentro de Información de software.",
                "Abrir información del teléfono" to { a.launch(Intent(Settings.ACTION_DEVICE_INFO_SETTINGS)) })
            step("Vincula Shizuku, solo la primera vez", running || reader.paired,
                "Con el wifi conectado:\n\n" +
                    "a) Abre Shizuku y, en Iniciar vía Depuración inalámbrica, toca Emparejar. Permite sus notificaciones.\n\n" +
                    "b) En las opciones de desarrollador, activa Depuración USB y Depuración inalámbrica.\n\n" +
                    "c) Toca el texto Depuración inalámbrica para entrar y elige Vincular dispositivo con código de sincronización. Aparecerán seis cifras.\n\n" +
                    "d) Sin cerrar esa ventana, baja la barra de notificaciones y escribe las seis cifras en la de Shizuku." + maker(),
                "Abrir Shizuku" to ::shizuku, "Abrir opciones de desarrollador" to { a.launch(Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS)) })
            step("Inicia Shizuku", running,
                "En Shizuku, en Iniciar vía Depuración inalámbrica, toca Iniciar y espera a que diga que está en ejecución. Si falla, apaga y enciende la depuración inalámbrica.\n\nHay que repetir solo este paso cada vez que reinicies el móvil." + if (Build.VERSION.SDK_INT >= 33) " Las versiones recientes de Shizuku pueden hacerlo solas en un wifi de confianza." else "",
                "Abrir Shizuku" to ::shizuku)
        } else step("Inicia Shizuku con un ordenador", running, "En tu versión de Android hace falta conectar el móvil a un ordenador por USB, y repetirlo cada vez que lo reinicies. La guía oficial explica cómo, en inglés.",
            "Ver la guía oficial" to { web("https://shizuku.rikka.app/guide/setup/") }, "Abrir Shizuku" to ::shizuku)
        step("Autoriza a Netto", ready, "Cuando Shizuku esté en marcha, vuelve aquí y toca Autorizar a Netto, arriba. Después toca Permitir siempre.")
        add(ui.hint("Para dejarlo todo como estaba: toca Desactivar, desinstala Shizuku y apaga las opciones de desarrollador."))
    }

    /** Ajustes que la guía de Shizuku pide en algunas marcas. */
    private fun maker() = when (Build.MANUFACTURER.lowercase()) {
        "xiaomi", "redmi", "poco" -> "\n\nEn Xiaomi, Redmi y POCO: activa también Depuración USB (ajustes de seguridad), y si no puedes escribir el código, cambia el estilo de las notificaciones a Android."
        "oppo", "oneplus", "realme" -> "\n\nEn OPPO y OnePlus: en las opciones de desarrollador, desactiva la supervisión de permisos."
        else -> ""
    }
}
