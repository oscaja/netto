plugins { id("com.android.application") }

android {
    namespace = "io.github.oscaja.netto"
    compileSdk = 36
    defaultConfig {
        applicationId = "io.github.oscaja.netto"
        minSdk = 26
        targetSdk = 36
        versionCode = 1
        versionName = "0.1.0"
    }
    // La clave no está en el repositorio. Sin ella se compila igual, pero el APK queda sin firmar.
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
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            signingConfig = signingConfigs.findByName("netto")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    // La interfaz está solo en español y se escribe junto al código, como en la versión de Windows.
    lint { disable += setOf("SetTextI18n", "HardcodedText"); textReport = true }
}

dependencies {
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20250517")
}
