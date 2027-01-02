// Ventana única. Cada sección es una Page y se apilan para poder volver atrás.
package io.github.oscaja.netto

import android.app.Activity
import android.app.AlertDialog
import android.content.ActivityNotFoundException
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.MediaStore
import android.view.View
import android.view.WindowInsets
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import android.window.OnBackInvokedCallback
import android.window.OnBackInvokedDispatcher
import java.io.File
import java.util.concurrent.CancellationException
import kotlin.concurrent.thread

abstract class Page(val a: MainActivity, val title: String) {
    val ui get() = a.ui
    val cancel = Cancel()
    /** Se crea una vez y se reutiliza al volver atrás. */
    val view: View by lazy { build() }
    protected abstract fun build(): View
    /** Al mostrarse y al volver de los Ajustes, por si ha cambiado algo. */
    open fun shown() {}
    /** Al dejar de verse: aquí se para lo que trabaja solo. */
    open fun hidden() {}
    /** true si la página ya ha atendido el botón Atrás. */
    open fun back() = false
}

class MainActivity : Activity() {
    lateinit var ui: Ui; private set
    lateinit var device: Device; private set
    lateinit var history: History; private set
    val trash get() = Trash(device.roots())
    private lateinit var content: FrameLayout
    private lateinit var titleText: TextView
    private lateinit var backButton: View
    private val stack = ArrayList<Page>()
    private var backCallback: Any? = null

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        ui = Ui(this); device = Device(applicationContext); history = History(File(filesDir, "historial.txt"))
        backButton = ImageView(this).apply {
            setImageResource(R.drawable.ic_back); setColorFilter(ui.color(R.color.ink)); setPadding(ui.dp(12), ui.dp(12), ui.dp(12), ui.dp(12))
            contentDescription = "Volver"; setOnClickListener { goBack() }
        }
        titleText = ui.text("", 22f, bold = true).apply { if (Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true }
        content = FrameLayout(this)
        val bar = LinearLayout(this).apply {
            gravity = android.view.Gravity.CENTER_VERTICAL; minimumHeight = ui.dp(60); setPadding(ui.dp(4), 0, ui.dp(16), 0)
            addView(backButton, LinearLayout.LayoutParams(ui.dp(48), ui.dp(48)))
            addView(titleText, LinearLayout.LayoutParams(0, WRAP, 1f).apply { marginStart = ui.dp(4) })
        }
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; setBackgroundColor(ui.color(R.color.back))
            addView(bar, LinearLayout.LayoutParams(FILL, WRAP)); addView(content, LinearLayout.LayoutParams(FILL, 0, 1f))
        }
        // Desde Android 15 la ventana llega hasta los bordes: hay que apartarse de las barras del sistema.
        if (Build.VERSION.SDK_INT >= 30) {
            window.setDecorFitsSystemWindows(false)
            root.setOnApplyWindowInsetsListener { v, insets ->
                val i = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout() or WindowInsets.Type.ime())
                v.setPadding(i.left, i.top, i.right, i.bottom)
                WindowInsets.CONSUMED
            }
        }
        setContentView(root)
        (state?.getStringArrayList(STACK) ?: arrayListOf(HOME)).forEach { name -> Pages.create(this, name)?.let(stack::add) }
        if (stack.isEmpty()) stack += Pages.create(this, HOME)!!
        display()
    }

    override fun onResume() { super.onResume(); stack.last().shown() }
    override fun onPause() { stack.last().hidden(); super.onPause() }
    override fun onSaveInstanceState(out: Bundle) { super.onSaveInstanceState(out); out.putStringArrayList(STACK, ArrayList(stack.map { it.title })) }
    override fun onDestroy() { stack.forEach { it.cancel.cancel() }; super.onDestroy() }

    fun open(name: String) { push(Pages.create(this, name) ?: return) }

    fun push(page: Page) { stack.last().hidden(); stack += page; display(1); page.shown() }

    /** from: 1 al entrar en una sección, -1 al volver, 0 sin movimiento. Android lo omite si el usuario ha quitado las animaciones. */
    private fun display(from: Int = 0) {
        val page = stack.last()
        content.removeAllViews()
        content.addView(page.view, FrameLayout.LayoutParams(FILL, FILL))
        page.view.animate().cancel()
        page.view.alpha = if (from == 0) 1f else 0f; page.view.translationX = from * ui.dp(24).toFloat()
        if (from != 0) page.view.animate().alpha(1f).translationX(0f).setDuration(180)
        titleText.text = page.title
        backButton.visibility = if (stack.size > 1) View.VISIBLE else View.GONE
        if (stack.size > 1) titleText.setPadding(0, 0, 0, 0) else titleText.setPadding(ui.dp(12), 0, 0, 0)
        if (Build.VERSION.SDK_INT >= 33) listenBack(stack.size > 1)
    }

    /** En la pantalla de inicio se deja que Android cierre la aplicación con su animación. */
    @android.annotation.TargetApi(33)
    private fun listenBack(on: Boolean) {
        val current = backCallback as OnBackInvokedCallback?
        if (on && current == null) backCallback = OnBackInvokedCallback { goBack() }.also { onBackInvokedDispatcher.registerOnBackInvokedCallback(OnBackInvokedDispatcher.PRIORITY_DEFAULT, it) }
        else if (!on && current != null) { onBackInvokedDispatcher.unregisterOnBackInvokedCallback(current); backCallback = null }
    }

    private fun goBack() {
        if (stack.last().back()) return
        if (stack.size == 1) { finish(); return }
        stack.removeAt(stack.size - 1).let { it.hidden(); it.cancel.cancel() }
        display(-1)
        stack.last().shown()
    }

    @android.annotation.SuppressLint("GestureBackNavigation") // desde Android 13 lo atiende listenBack
    @Deprecated("Solo lo usa Android 12 y anteriores")
    override fun onBackPressed() = goBack()

    /** Trabaja en segundo plano y vuelve a la pantalla con el resultado, si la página sigue abierta. */
    fun <T> work(cancel: Cancel, task: () -> T, failed: (String) -> Unit, done: (T) -> Unit) {
        thread {
            val result = try { Result.success(task()) } catch (_: CancellationException) { return@thread } catch (e: Exception) { Result.failure(e) }
            runOnUiThread { if (!isDestroyed && !cancel.cancelled) result.fold(done) { failed(it.message ?: it.javaClass.simpleName) } }
        }
    }

    fun confirm(title: String, text: String, action: String, yes: () -> Unit) {
        AlertDialog.Builder(this).setTitle(title).setMessage(text).setNegativeButton("Cancelar", null).setPositiveButton(action) { _, _ -> yes() }.show()
    }

    fun toast(text: String) = Toast.makeText(this, text, Toast.LENGTH_LONG).show()

    @Suppress("DEPRECATION") // algunas pantallas de Android exigen saber quién las abre
    fun launch(intent: Intent) {
        try { startActivityForResult(intent, 1) }
        catch (_: ActivityNotFoundException) { toast("Este equipo no tiene esa pantalla de ajustes.") }
        catch (_: SecurityException) { toast("Este equipo no deja abrir esa pantalla.") }
    }

    /** Abre un archivo con la aplicación que elija Android. */
    fun openFile(file: File) {
        val table = MediaStore.Files.getContentUri("external")
        val columns = arrayOf(MediaStore.Files.FileColumns._ID, MediaStore.Files.FileColumns.MIME_TYPE)
        val found = try {
            contentResolver.query(table, columns, MediaStore.Files.FileColumns.DATA + "=?", arrayOf(file.path), null)?.use {
                if (it.moveToFirst()) Uri.withAppendedPath(table, it.getLong(0).toString()) to it.getString(1) else null
            }
        } catch (_: Exception) { null }
        if (found == null) { toast("Android no permite abrir este archivo desde aquí."); return }
        try { startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(found.first, found.second ?: "*/*").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)) }
        catch (_: ActivityNotFoundException) { toast("No hay ninguna aplicación que abra este archivo.") }
        catch (_: SecurityException) { toast("Android no permite abrir este archivo desde aquí.") }
    }

    companion object { private const val STACK = "paginas"; const val HOME = "Netto" }
}
