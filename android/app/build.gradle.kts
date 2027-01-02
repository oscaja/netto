plugins { id("com.android.application") }

android {
    namespace = "io.github.oscaja.netto"
    compileSdk = 36
    defaultConfig {
        applicationId = "io.github.oscaja.netto"
        minSdk = 26
        targetSdk = 36
        // «-Pvieja» crea una versión antigua, para probar la actualización en el emulador.
        val old = providers.gradleProperty("vieja").isPresent
        versionCode = if (old) 1 else 5
        versionName = "0.5.0"
        if (old) versionName = "0.1.0"
    }
    // La clave no está en el repositorio. Sin ella se firma con una provisional, solo para probar.
    val key = System.getenv("NETTO_KEYSTORE")
    if (key != null) signingConfigs.create("netto") {
        storeFile = file(key)
        storePassword = System.getenv("NETTO_KEYSTORE_PASSWORD")
        keyAlias = "netto"
        keyPassword = System.getenv("NETTO_KEYSTORE_PASSWORD")
    }
    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("netto") ?: signingConfigs.getByName("debug")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    // La interfaz está solo en español y se escribe junto al código, como en la versión de Windows.
    lint { disable += setOf("SetTextI18n", "HardcodedText"); textReport = true }
}

/** La lista de fabricantes es la misma que usa la versión de Windows. Se renombra porque Android descomprime los .gz por su cuenta. */
abstract class Makers : DefaultTask() {
    @get:InputFile abstract val list: RegularFileProperty
    @get:OutputDirectory abstract val out: DirectoryProperty
    @TaskAction fun copy() { list.get().asFile.copyTo(out.file("fabricantes.bin").get().asFile, true) }
}
val makers = tasks.register<Makers>("fabricantes") { list = rootProject.layout.projectDirectory.file("../assets/fabricantes.gz") }
androidComponents { onVariants { it.sources.assets?.addGeneratedSourceDirectory(makers, Makers::out) } }

dependencies {
    // Solo para leer la MAC de los equipos de la red, si el usuario lo activa.
    implementation("dev.rikka.shizuku:api:13.1.5")
    implementation("dev.rikka.shizuku:provider:13.1.5")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20250517")
}
