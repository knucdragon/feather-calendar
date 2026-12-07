import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

// 서명 키: 같은 키로 서명해야 휴대폰에서 '업데이트'로 설치됨 (가족용 비공개 저장소에 보관)
val keystoreProps = Properties().apply {
    val f = rootProject.file("keystore/keystore.properties")
    if (f.exists()) f.inputStream().use { load(it) }
}
val keystorePassword: String = System.getenv("FC_KEYSTORE_PASSWORD") ?: keystoreProps.getProperty("password") ?: ""

android {
    namespace = "kr.featherx.calendar"
    compileSdk = 35

    defaultConfig {
        applicationId = "kr.featherx.calendar"
        minSdk = 26
        targetSdk = 35
        val ciRun = System.getenv("GITHUB_RUN_NUMBER")?.toIntOrNull()
        versionCode = ciRun ?: 1
        versionName = "0.1.${ciRun ?: 0}"
        resourceConfigurations += listOf("ko")
    }

    signingConfigs {
        create("feather") {
            storeFile = rootProject.file("keystore/feather-calendar.jks")
            storePassword = keystorePassword
            keyAlias = "feather"
            keyPassword = keystorePassword
        }
    }

    buildTypes {
        release {
            // 가볍게: 쓰지 않는 코드·자원은 빼고 줄임
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.getByName("feather")
        }
        debug {
            signingConfig = signingConfigs.getByName("feather")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
    buildFeatures {
        compose = true
        buildConfig = true
    }
    lint {
        abortOnError = false
        checkReleaseBuilds = false
    }
    packaging {
        resources {
            excludes += setOf("/META-INF/{AL2.0,LGPL2.1}", "/META-INF/*.version", "/kotlin/**", "DebugProbesKt.bin")
        }
    }
    testOptions {
        unitTests.isReturnDefaultValues = true
    }
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(composeBom)
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")

    testImplementation("junit:junit:4.13.2")
}
