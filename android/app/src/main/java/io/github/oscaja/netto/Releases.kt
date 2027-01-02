// Aviso de versiones nuevas. Las de Android llevan etiquetas android-vX.Y.Z para no mezclarse con las de Windows.
package io.github.oscaja.netto

import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import org.json.JSONArray

/** apk y sums son las direcciones de la descarga y de su suma de comprobación. Vacías si faltan. */
class Release(val version: String, val notes: String, val page: String, val apk: String = "", val sums: String = "")

object Releases {
    private const val URL_LIST = "https://api.github.com/repos/oscaja/netto/releases?per_page=50"
    private const val FEED = "https://github.com/oscaja/netto/releases.atom"
    private const val PAGE = "https://github.com/oscaja/netto/releases/tag/"
    private const val FILES = "https://github.com/oscaja/netto/releases/download/"
    private val tag = Regex("""android-v(\d{1,5}\.\d{1,5}\.\d{1,5})""")

    /** La versión de Android más alta que esté publicada, o null si no hay ninguna. */
    fun parse(json: String): Release? {
        val list = JSONArray(json)
        return (0 until list.length()).map { list.getJSONObject(it) }.filter { !it.optBoolean("draft") && !it.optBoolean("prerelease") }.mapNotNull { o ->
            val name = o.optString("tag_name")
            tag.matchEntire(name)?.let {
                val assets = o.optJSONArray("assets") ?: JSONArray()
                fun file(wanted: String) = (0 until assets.length()).map { assets.getJSONObject(it) }.firstOrNull { it.optString("name") == wanted }?.optString("browser_download_url")?.takeIf { it == "$FILES$name/$wanted" }.orEmpty()
                Release(it.groupValues[1], o.optString("body").trim(), PAGE + name, file("Netto.apk"), file("SHA256SUMS.txt"))
            }
        }.maxWithOrNull { a, b -> compare(a.version, b.version) }
    }

    /** Lo mismo con la lista pública de la web, que no trae los archivos ni las novedades en texto. */
    fun parseFeed(xml: String) = Regex("href=\"" + Regex.escape(PAGE) + tag.pattern + "\"").findAll(xml).map { it.groupValues[1] }.maxWithOrNull(::compare)
        ?.let { Release(it, "", "${PAGE}android-v$it", "${FILES}android-v$it/Netto.apk", "${FILES}android-v$it/SHA256SUMS.txt") }

    /** La suma de Netto.apk en un archivo hecho con sha256sum. */
    fun checksum(text: String) = Regex("(?m)^([0-9a-f]{64}) [ *]Netto\\.apk\\s*$").find(text)?.groupValues?.get(1)

    fun compare(a: String, b: String): Int {
        val x = a.split("."); val y = b.split(".")
        for (i in 0 until maxOf(x.size, y.size)) {
            val d = (x.getOrNull(i)?.toIntOrNull() ?: 0).compareTo(y.getOrNull(i)?.toIntOrNull() ?: 0)
            if (d != 0) return d
        }
        return 0
    }

    /** GitHub limita las consultas por dirección de internet, y muchos operadores la comparten entre clientes. Si la rechaza, queda la lista de la web. */
    fun latest(): Release? = try { parse(read(URL_LIST)) } catch (_: IOException) { parseFeed(read(FEED)) }

    private fun read(address: String): String {
        val c = URL(address).openConnection() as HttpURLConnection
        c.connectTimeout = 10000; c.readTimeout = 10000
        c.setRequestProperty("User-Agent", "Netto")
        try { return c.inputStream.bufferedReader().use { it.readText() } } finally { c.disconnect() }
    }
}
