// Descarga e instala la versión nueva de Netto. Android pregunta siempre antes de instalar y exige que la firma sea la misma.
package io.github.oscaja.netto

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageInstaller
import android.os.Build
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

class Updater(private val a: MainActivity) {
    fun permitted() = a.packageManager.canRequestPackageInstalls()

    /** Tarda: no llamar desde la pantalla. Devuelve el archivo ya comprobado. */
    fun download(r: Release, cancel: Cancel, progress: (Int) -> Unit): File {
        val sum = open(r.sums).run { try { inputStream.bufferedReader().use { it.readText() } } finally { disconnect() } }
        val expected = Releases.checksum(sum) ?: throw IOException("falta la suma de comprobación")
        val file = File(a.cacheDir, "Netto.apk")
        val c = open(r.apk)
        try {
            val total = c.contentLengthLong
            c.inputStream.use { input -> file.outputStream().use { out ->
                val buffer = ByteArray(32768); var done = 0L; var shown = -1
                while (true) {
                    cancel.check()
                    val n = input.read(buffer)
                    if (n < 0) break
                    out.write(buffer, 0, n); done += n
                    if (done > LIMIT) throw IOException("el archivo es demasiado grande")
                    val percent = if (total > 0) (done * 100 / total).toInt() else 0
                    if (percent != shown) { shown = percent; progress(percent) }
                }
            } }
        } finally { c.disconnect() }
        if (Storage.hash(file, Long.MAX_VALUE, cancel) != expected) { file.delete(); throw IOException("la descarga ha llegado dañada. Vuelve a intentarlo") }
        return file
    }

    private fun open(address: String) = (URL(address).openConnection() as HttpURLConnection).apply {
        connectTimeout = 15000; readTimeout = 15000; setRequestProperty("User-Agent", "Netto")
        if (responseCode != 200) throw IOException("GitHub ha contestado $responseCode")
    }

    /** Entrega el archivo a Android, que pregunta al usuario. failed recibe el motivo si no se instala. */
    @SuppressLint("UnspecifiedRegisterReceiverFlag") // antes de Android 13 no existe; el aviso va dirigido solo a Netto
    fun install(file: File, failed: (String) -> Unit) {
        val installer = a.packageManager.packageInstaller
        installer.mySessions.forEach { try { installer.abandonSession(it.sessionId) } catch (_: SecurityException) { } }
        val app = a.applicationContext
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(c: Context, i: Intent) {
                val status = i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
                if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
                    @Suppress("DEPRECATION") (i.getParcelableExtra(Intent.EXTRA_INTENT) as Intent?)?.let(a::launch)
                    return
                }
                app.unregisterReceiver(this)
                file.delete()
                if (status != PackageInstaller.STATUS_SUCCESS) failed(when (status) {
                    PackageInstaller.STATUS_FAILURE_ABORTED -> "No se ha instalado: lo has cancelado."
                    PackageInstaller.STATUS_FAILURE_STORAGE -> "No se ha instalado: falta espacio."
                    PackageInstaller.STATUS_FAILURE_CONFLICT, PackageInstaller.STATUS_FAILURE_INCOMPATIBLE -> "No se ha instalado: la versión que tienes lleva otra firma. Será una de prueba: desinstálala y descarga Netto de GitHub."
                    PackageInstaller.STATUS_FAILURE_BLOCKED -> "No se ha instalado: este móvil lo ha bloqueado."
                    else -> "No se ha podido instalar. Descárgala de GitHub."
                })
            }
        }
        if (Build.VERSION.SDK_INT >= 33) app.registerReceiver(receiver, IntentFilter(ACTION), Context.RECEIVER_NOT_EXPORTED) else app.registerReceiver(receiver, IntentFilter(ACTION))
        try {
            val id = installer.createSession(PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply { setAppPackageName(a.packageName) })
            installer.openSession(id).use { s ->
                s.openWrite("netto", 0, file.length()).use { out -> file.inputStream().use { it.copyTo(out) }; s.fsync(out) }
                // Android rellena el resultado en este aviso: por eso debe poder modificarse.
                s.commit(PendingIntent.getBroadcast(app, id, Intent(ACTION).setPackage(a.packageName), PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0).intentSender)
            }
        } catch (e: Exception) { app.unregisterReceiver(receiver); failed("No se ha podido instalar: ${e.message}") }
    }

    private companion object { const val ACTION = "io.github.oscaja.netto.INSTALADA"; const val LIMIT = 100_000_000L }
}
