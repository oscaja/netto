// Lo que Android cuenta del equipo: almacenamiento, aplicaciones, batería, seguridad y red.
package io.github.oscaja.netto

import android.Manifest
import android.accessibilityservice.AccessibilityServiceInfo
import android.app.ActivityManager
import android.app.AppOpsManager
import android.app.KeyguardManager
import android.app.admin.DevicePolicyManager
import android.app.usage.StorageStatsManager
import android.app.usage.UsageStatsManager
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ApplicationInfo
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.BatteryManager
import android.os.Build
import android.os.Environment
import android.os.PowerManager
import android.os.Process
import android.os.SystemClock
import android.os.storage.StorageManager
import android.provider.Settings
import android.view.accessibility.AccessibilityManager
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URL
import java.time.LocalDate
import java.time.temporal.ChronoUnit

/** Una fila de información. page o intent dicen adónde lleva su botón. */
class Info(val name: String, val value: String, val detail: String = "", val warning: Boolean = false, val page: String? = null, val intent: Intent? = null) {
    fun on(newPage: String, newName: String = name) = Info(newName, value, detail, warning, newPage)
}

class App(val pkg: String, val name: String, val system: Boolean, val enabled: Boolean, val installed: Long) {
    var size = -1L; var cache = 0L; var lastUsed = 0L
    /** Tiempo que ha trabajado sin estar en pantalla en la última semana, con un aviso permanente de Android. 0 si no se sabe. */
    var hidden = 0L
    /** Exenta del ahorro de batería de Android: puede trabajar cuando quiera. */
    var unlimited = false
}

/** Las que instaló el usuario y más trabajan sin que las vea, primero. */
fun List<App>.busy(own: String) = filter { !it.system && it.enabled && it.pkg != own && (it.hidden >= 3_600_000 || it.unlimited) }.sortedWith(compareByDescending<App> { it.hidden }.thenBy { it.name })

/** Las que instaló el usuario y no ha abierto en 6 meses. */
fun List<App>.unused(own: String, now: Long) = (now - 180 * Device.DAY).let { old -> filter { !it.system && it.pkg != own && it.installed < old && it.lastUsed < old } }

class Device(private val c: Context) {
    private inline fun <reified T> service(): T = c.getSystemService(T::class.java)

    // --- Permisos ---

    fun canReadFiles() = if (Build.VERSION.SDK_INT >= 30) Environment.isExternalStorageManager()
        else c.checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED

    @Suppress("DEPRECATION") // la función nueva solo existe desde Android 10
    fun canReadUsage() = service<AppOpsManager>().checkOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS, Process.myUid(), c.packageName) == AppOpsManager.MODE_ALLOWED

    // --- Almacenamiento ---

    fun roots(): List<File> = if (Build.VERSION.SDK_INT < 30) listOf(Environment.getExternalStorageDirectory())
        else service<StorageManager>().storageVolumes.filter { it.state == Environment.MEDIA_MOUNTED }.mapNotNull { it.directory }

    fun rootName(root: File) = if (root == Environment.getExternalStorageDirectory()) "Almacenamiento interno" else "Tarjeta o unidad ${root.name}"

    fun total() = service<StorageStatsManager>().getTotalBytes(StorageManager.UUID_DEFAULT)
    fun free() = service<StorageStatsManager>().getFreeBytes(StorageManager.UUID_DEFAULT)

    fun storage(): Info {
        val free = free(); val total = total(); val low = free < total / 10
        return Info("Espacio libre", bytes(free), "De ${bytes(total)}." + if (low) " Queda menos del 10 %: Android puede ir más lento y dejar de actualizarse." else "", low, "Almacenamiento")
    }

    /** Reparto por tipo, con las cifras de Android. null sin el permiso de datos de uso. */
    fun shares(): Shares? = if (!canReadUsage()) null else try {
        val stats = service<StorageStatsManager>()
        val user = Process.myUserHandle()
        val files = stats.queryExternalStatsForUser(StorageManager.UUID_DEFAULT, user)
        val apps = stats.queryStatsForUser(StorageManager.UUID_DEFAULT, user)
        Storage.shares(total(), free(), apps.appBytes + apps.dataBytes, files.imageBytes, files.videoBytes, files.audioBytes, files.totalBytes - files.appBytes)
    } catch (_: IOException) { null } catch (_: SecurityException) { null }

    // --- Revisión ---

    /** Lo que se comprueba sin usar internet. El inicio y Revisión parten de aquí: así no se contradicen. */
    fun review(): List<Info> {
        val rows = arrayListOf(storage())
        val alerts = security().filter { it.warning }
        if (alerts.isEmpty()) rows += Info("Seguridad", "Sin avisos", "", page = "Seguridad") else rows += alerts.map { it.on("Seguridad") }
        val battery = battery()
        val bad = battery.filter { it.warning }
        if (bad.isEmpty()) rows += Info("Batería", battery[0].value, battery.getOrNull(1)?.value.orEmpty(), page = "Batería") else rows += bad.map { it.on("Batería", "Batería") }
        return rows
    }

    fun reviewNetwork() = network()[0].on("Red", "Red")

    // --- Aplicaciones ---

    fun apps(cancel: Cancel): List<App> {
        val pm = c.packageManager
        val usage = canReadUsage()
        val stats = service<StorageStatsManager>()
        val now = System.currentTimeMillis()
        val used = if (usage) service<UsageStatsManager>().queryAndAggregateUsageStats(now - 365L * DAY, now) else emptyMap()
        val week = if (usage && Build.VERSION.SDK_INT >= 29) service<UsageStatsManager>().queryAndAggregateUsageStats(now - 7 * DAY, now) else emptyMap()
        val power = service<PowerManager>()
        return pm.getInstalledPackages(0).mapNotNull { p ->
            cancel.check()
            val info = p.applicationInfo ?: return@mapNotNull null
            App(p.packageName, info.loadLabel(pm).toString(), info.flags and ApplicationInfo.FLAG_SYSTEM != 0, info.enabled, p.firstInstallTime).apply {
                if (usage) try {
                    val s = stats.queryStatsForPackage(info.storageUuid, pkg, Process.myUserHandle())
                    size = s.appBytes + s.dataBytes; cache = s.cacheBytes // dataBytes ya incluye la caché
                } catch (_: Exception) { } // la aplicación puede haberse quitado mientras tanto
                lastUsed = used[pkg]?.lastTimeUsed ?: 0
                if (Build.VERSION.SDK_INT >= 29) hidden = week[pkg]?.totalTimeForegroundServiceUsed ?: 0
                unlimited = power.isIgnoringBatteryOptimizations(pkg)
            }
        }
    }

    // --- Optimizar ---

    /** Lo que puede hacer que el móvil vaya lento, con datos de Android. Solo mira. */
    fun slow(cancel: Cancel): List<Info> {
        val rows = arrayListOf(storage())
        val power = service<PowerManager>()
        if (Build.VERSION.SDK_INT >= 29) {
            val hot = power.currentThermalStatus >= PowerManager.THERMAL_STATUS_MODERATE
            rows += Info("Temperatura", if (hot) "Demasiado caliente" else "Bien", if (hot) "Android está frenando el procesador para enfriarlo. Deja de cargarlo, quítale la funda y cierra el juego o la cámara." else "El calor no está frenando el procesador.", hot, "Batería")
        }
        val saver = power.isPowerSaveMode
        rows += Info("Ahorro de batería", if (saver) "Activado" else "Apagado", if (saver) "Alarga la batería a cambio de velocidad. Apágalo cuando no lo necesites." else "No está limitando la velocidad.", saver, intent = Intent(Settings.ACTION_BATTERY_SAVER_SETTINGS))
        val days = SystemClock.elapsedRealtime() / DAY
        rows += Info("Sin reiniciar desde hace", if (days == 0L) "Menos de un día" else count(days.toInt(), "día", "días"), if (days >= 14) "Reinícialo: cierra lo que se haya quedado atascado. Mantén pulsado el botón de encendido y elige Reiniciar." else "Si lo notas lento, reiniciar es lo primero que conviene probar.", days >= 14)
        if (canReadUsage()) {
            val apps = apps(cancel)
            val busy = apps.busy(c.packageName)
            rows += Info("Trabajan en segundo plano", if (busy.isEmpty()) "Ninguna" else count(busy.size, "aplicación", "aplicaciones"), if (busy.isEmpty()) "Ninguna de las que instalaste destaca." else "Mira cuáles son y limita las que no necesites: " + busy.take(3).joinToString { it.name } + if (busy.size > 3) "…" else ".", page = "Segundo plano")
            val unused = apps.unused(c.packageName, System.currentTimeMillis())
            rows += Info("Aplicaciones sin usar", if (unused.isEmpty()) "Ninguna" else "${unused.size}", if (unused.isEmpty()) "" else "No las has abierto en 6 meses. Quitarlas libera espacio y evita que trabajen por su cuenta.", page = "Aplicaciones")
        } else rows += Info("Aplicaciones", "Falta permiso", "Netto necesita permiso para ver cuáles trabajan en segundo plano y cuáles no usas.", page = "Segundo plano")
        val motion = Settings.Global.getFloat(c.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) > 0
        rows += Info("Animaciones", if (motion) "Activadas" else "Quitadas", if (motion) "En un móvil lento, quitarlas hace que las pantallas aparezcan antes. Está en Accesibilidad, Color y movimiento, Quitar animaciones. El nombre cambia según el fabricante." else "Las pantallas aparecen sin esperas.", intent = Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS))
        return rows.sortedByDescending { it.warning }
    }

    // --- Batería ---

    fun battery(): List<Info> {
        val b = c.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED)) ?: return listOf(Info("Batería", "Sin datos"))
        fun int(name: String) = b.getIntExtra(name, -1)
        val level = int(BatteryManager.EXTRA_LEVEL) * 100 / maxOf(1, int(BatteryManager.EXTRA_SCALE))
        val degrees = int(BatteryManager.EXTRA_TEMPERATURE) / 10.0
        val rows = ArrayList<Info>()
        rows += Info("Carga", "$level %", when (int(BatteryManager.EXTRA_STATUS)) {
            BatteryManager.BATTERY_STATUS_CHARGING -> "Cargando" + when (int(BatteryManager.EXTRA_PLUGGED)) {
                BatteryManager.BATTERY_PLUGGED_USB -> " por USB."; BatteryManager.BATTERY_PLUGGED_WIRELESS -> " sin cable."; else -> " con el cargador."
            }
            BatteryManager.BATTERY_STATUS_FULL -> "Carga completa."
            else -> "Sin cargar."
        })
        val health = when (int(BatteryManager.EXTRA_HEALTH)) {
            BatteryManager.BATTERY_HEALTH_GOOD -> "Buen estado" to ""
            BatteryManager.BATTERY_HEALTH_DEAD -> "Agotada" to "Android recomienda cambiarla. Llévalo a un servicio técnico."
            BatteryManager.BATTERY_HEALTH_OVERHEAT -> "Demasiado caliente" to "Deja de cargarlo y ponlo en un sitio fresco."
            BatteryManager.BATTERY_HEALTH_COLD -> "Demasiado fría" to "Espera a que se temple antes de cargarlo."
            BatteryManager.BATTERY_HEALTH_OVER_VOLTAGE -> "Tensión excesiva" to "Desconecta el cargador y prueba con otro."
            BatteryManager.BATTERY_HEALTH_UNSPECIFIED_FAILURE -> "Con fallos" to "Android detecta un fallo sin decir cuál. Llévalo a un servicio técnico."
            else -> "Sin datos" to "El fabricante no lo comunica."
        }
        rows += Info("Estado", health.first, health.second, health.first !in setOf("Buen estado", "Sin datos"))
        if (int(BatteryManager.EXTRA_TEMPERATURE) > 0) rows += Info("Temperatura", "%.1f °C".format(spanish, degrees), if (degrees >= 45) "Está caliente. El calor es lo que más desgasta la batería." else "", degrees >= 45)
        if (int(BatteryManager.EXTRA_VOLTAGE) > 0) rows += Info("Tensión", "%.2f V".format(spanish, int(BatteryManager.EXTRA_VOLTAGE) / 1000.0))
        val cycles = if (Build.VERSION.SDK_INT >= 34) int(BatteryManager.EXTRA_CYCLE_COUNT) else -1
        rows += Info("Ciclos de carga", if (cycles > 0) "$cycles" else "Sin datos", if (cycles > 0) "Un ciclo equivale a gastar el 100 % de la batería." else "Hace falta Android 14 y que el fabricante lo comunique.")
        return rows
    }

    // --- Seguridad ---

    fun security(): List<Info> {
        val rows = ArrayList<Info>()
        val patch = try { LocalDate.parse(Build.VERSION.SECURITY_PATCH) } catch (_: Exception) { null }
        val months = patch?.let { ChronoUnit.MONTHS.between(it, LocalDate.now()) }
        rows += Info("Parche de seguridad", patch?.let { date(it) } ?: "Sin datos",
            if (months != null && months >= 6) "Tiene $months meses. Busca actualizaciones; si no hay, puede que el fabricante ya no dé soporte." else "Corrige fallos de Android ya conocidos.",
            months != null && months >= 6, intent = systemUpdate())
        val lock = service<KeyguardManager>().isDeviceSecure
        rows += Info("Bloqueo de pantalla", if (lock) "Activado" else "Sin proteger", if (lock) "Pide PIN, patrón, contraseña o huella." else "Cualquiera que coja el equipo puede entrar.", !lock, intent = Intent(Settings.ACTION_SECURITY_SETTINGS))
        val crypt = service<DevicePolicyManager>().storageEncryptionStatus
        val encrypted = crypt in setOf(DevicePolicyManager.ENCRYPTION_STATUS_ACTIVE, DevicePolicyManager.ENCRYPTION_STATUS_ACTIVE_DEFAULT_KEY, DevicePolicyManager.ENCRYPTION_STATUS_ACTIVE_PER_USER)
        rows += Info("Cifrado", if (encrypted) "Activado" else "Desactivado", if (encrypted) "Sin desbloquear el equipo no se pueden leer tus datos." else "Quien tenga el equipo podría leer tus datos.", !encrypted)
        val adb = Settings.Global.getInt(c.contentResolver, Settings.Global.ADB_ENABLED, 0) == 1
        val shizuku = MacReader(c).wanted // la ha activado a propósito: no es un descuido
        rows += Info("Depuración USB", if (adb) "Activada" else "Desactivada", if (!adb) "" else if (shizuku) "Permite controlar el equipo desde un ordenador autorizado. La necesita Shizuku, que usas para ver la MAC de los dispositivos." else "Permite controlar el equipo desde un ordenador autorizado. Apágala si no la usas.", adb && !shizuku,
            intent = if (adb) Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS) else null)
        // Estos dos permisos son los que más aprovechan las aplicaciones maliciosas.
        val pm = c.packageManager
        fun foreign(pkg: String) = try { pm.getApplicationInfo(pkg, 0).flags and ApplicationInfo.FLAG_SYSTEM == 0 } catch (_: PackageManager.NameNotFoundException) { true }
        fun names(pkgs: List<String>) = pkgs.distinct().filter(::foreign).map { try { pm.getApplicationInfo(it, 0).loadLabel(pm).toString() } catch (_: PackageManager.NameNotFoundException) { it } }
        val access = names(service<AccessibilityManager>().getEnabledAccessibilityServiceList(AccessibilityServiceInfo.FEEDBACK_ALL_MASK).map { it.resolveInfo.serviceInfo.packageName })
        rows += Info("Accesibilidad", if (access.isEmpty()) "Ninguna" else "${access.size}", if (access.isEmpty()) "Ninguna aplicación instalada por ti puede leer la pantalla y pulsar por ti."
            else "Pueden leer la pantalla y pulsar por ti: ${access.joinToString()}. Quita las que no reconozcas.", access.isNotEmpty(), intent = Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS))
        val admins = names(service<DevicePolicyManager>().activeAdmins.orEmpty().map { it.packageName })
        rows += Info("Administradores", if (admins.isEmpty()) "Ninguno" else "${admins.size}", if (admins.isEmpty()) "Ninguna aplicación instalada por ti administra el equipo."
            else "Pueden bloquear o borrar el equipo: ${admins.joinToString()}. Quita las que no reconozcas.", admins.isNotEmpty(), intent = Intent(Settings.ACTION_SECURITY_SETTINGS))
        rows += Info("Play Protect", "Compruébalo", "Android no deja que otras aplicaciones vean si está activo. Míralo en Google Play: tu foto, Play Protect.", intent = pm.getLaunchIntentForPackage("com.android.vending"))
        return rows
    }

    fun systemUpdate(): Intent = Intent("android.settings.SYSTEM_UPDATE_SETTINGS").takeIf { it.resolveActivity(c.packageManager) != null } ?: Intent(Settings.ACTION_DEVICE_INFO_SETTINGS)

    // --- Equipo ---

    fun about(): List<Info> {
        val memory = ActivityManager.MemoryInfo().also { service<ActivityManager>().getMemoryInfo(it) }
        val screen = c.resources.displayMetrics
        return listOf(
            Info("Modelo", "${Build.MANUFACTURER.replaceFirstChar { it.uppercase() }} ${Build.MODEL}"),
            Info("Android", Build.VERSION.RELEASE, "Nivel de API ${Build.VERSION.SDK_INT}."),
            Info("Procesador", if (Build.VERSION.SDK_INT >= 31) "${Build.SOC_MANUFACTURER} ${Build.SOC_MODEL}" else Build.HARDWARE, "${Runtime.getRuntime().availableProcessors()} núcleos, ${Build.SUPPORTED_ABIS.firstOrNull() ?: "?"}."),
            Info("Memoria", bytes(memory.totalMem), "${bytes(memory.availMem)} disponibles. Android la gestiona solo: cerrar aplicaciones no lo acelera."),
            Info("Almacenamiento", bytes(total()), "${bytes(free())} libres.", page = "Almacenamiento"),
            Info("Pantalla", "${screen.widthPixels} × ${screen.heightPixels}", "Zona que puede usar Netto."),
            Info("Encendido desde hace", (SystemClock.elapsedRealtime() / 60000).let { m -> if (m < 60) "$m min" else if (m < 2880) "${m / 60} h" else "${m / 1440} días" })
        )
    }

    // --- Red ---

    fun metered() = service<ConnectivityManager>().isActiveNetworkMetered

    /** Sigue el camino de la conexión. La primera fila es la conclusión. */
    fun network(): List<Info> {
        val cm = service<ConnectivityManager>()
        val net = cm.activeNetwork
        val caps = net?.let { cm.getNetworkCapabilities(it) }
            ?: return listOf(Info("Conclusión", "Sin conexión", "Revisa el Wi-Fi, los datos móviles o el modo avión.", true))
        val vpn = caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
        val wifi = caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
        val kind = when {
            wifi -> "Wi-Fi"
            caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) -> "Datos móviles"
            caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) -> "Cable"
            else -> "Otra"
        } + if (vpn) " con VPN" else ""
        val router = if (wifi && !vpn) cm.getLinkProperties(net)?.routes?.firstOrNull { it.isDefaultRoute && it.gateway is Inet4Address }?.gateway else null
        val answers = router?.let { try { it.isReachable(1500) } catch (_: IOException) { false } }
        val internet = connects("1.1.1.1") || connects("8.8.8.8")
        val dns = try { InetAddress.getAllByName("www.gstatic.com").isNotEmpty() } catch (_: IOException) { false }
        val portal = caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_CAPTIVE_PORTAL)
        val web = !portal && web()
        val signal = if (wifi && Build.VERSION.SDK_INT >= 29) caps.signalStrength.takeIf { it in -120..-1 } else null
        val weak = signal != null && signal < -75
        val end = when {
            portal -> Info("Conclusión", "Falta iniciar sesión", "La red pide aceptar condiciones o identificarse. Toca el aviso de Android o abre el navegador.", true)
            web && weak -> Info("Conclusión", "Señal débil", "Hay internet, pero el Wi-Fi llega flojo. Acércate al router.", true)
            web -> Info("Conclusión", "Todo funciona", "Si una web no carga, el problema está en esa web.")
            internet && !dns -> Info("Conclusión", "Falla el DNS", "Hay internet, pero no se traducen los nombres de las webs. Revisa DNS privado en los ajustes de red y reinicia el router.", true)
            internet || dns -> Info("Conclusión", "Web bloqueada", "Hay internet, pero las webs no cargan. Revisa la VPN o el bloqueador de anuncios.", true)
            wifi && answers == true -> Info("Conclusión", "Sin internet", "El router responde, pero no tiene internet. Reinícialo y, si sigue igual, llama a tu operador.", true)
            wifi -> Info("Conclusión", "Sin internet", "Reinicia el router y vuelve a conectar el Wi-Fi.", true)
            else -> Info("Conclusión", "Sin internet", "Comprueba la cobertura y que te queden datos.", true)
        }
        fun step(name: String, ok: Boolean, detail: String) = Info(name, if (ok) "Bien" else "Falla", detail, !ok)
        return listOfNotNull(end, Info("Conexión", kind, if (metered()) "Android la trata como de uso medido." else ""),
            signal?.let { Info("Señal Wi-Fi", if (it >= -60) "Buena" else if (!weak) "Normal" else "Débil", "$it dBm.", weak) },
            answers?.let { Info("Router", if (it) "Responde" else "No contesta", if (it) "" else "Algunos routers no contestan a esta prueba aunque funcionen.") },
            step("Internet", internet, "Conexión con 1.1.1.1 o 8.8.8.8."), step("DNS", dns, "Traduce los nombres de las webs."), step("Web", web, "Página de prueba de Google."))
    }

    private fun connects(address: String) = try { Socket().use { it.connect(InetSocketAddress(address, 443), 2500) }; true } catch (_: IOException) { false }

    private fun web(): Boolean {
        val connection = URL("https://www.gstatic.com/generate_204").openConnection() as HttpURLConnection
        connection.connectTimeout = 6000; connection.readTimeout = 6000; connection.instanceFollowRedirects = false; connection.useCaches = false
        return try { connection.responseCode == 204 } catch (_: IOException) { false } finally { connection.disconnect() }
    }

    companion object { const val DAY = 24L * 3600 * 1000 }
}
