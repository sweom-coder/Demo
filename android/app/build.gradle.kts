plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// 릴리스 서명키는 저장소에 넣지 않는다(GitHub Actions 비밀값으로 전달). 없으면 debug 키로 서명.
val releaseStore = providers.gradleProperty("RELEASE_STORE_FILE").orNull

android {
    namespace = "app.webmailnotifier"
    compileSdk = 35

    defaultConfig {
        applicationId = "app.webmailnotifier"
        minSdk = 26
        targetSdk = 35
        versionCode = 11
        versionName = "0.4.6"
    }

    signingConfigs {
        if (releaseStore != null) {
            create("release") {
                storeFile = file(releaseStore)
                storePassword = providers.gradleProperty("RELEASE_STORE_PASSWORD").get()
                keyAlias = providers.gradleProperty("RELEASE_KEY_ALIAS").get()
                keyPassword = providers.gradleProperty("RELEASE_KEY_PASSWORD").get()
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = if (releaseStore != null) signingConfigs.getByName("release")
            else signingConfigs.getByName("debug")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
    lint {
        abortOnError = false
    }
    testOptions {
        unitTests.isReturnDefaultValues = true
        // 화면·알림 코드를 휴대폰 없이 실행해 보는 시험(Robolectric)에 앱 리소스가 필요하다
        unitTests.isIncludeAndroidResources = true
    }
}

dependencies {
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    testImplementation("junit:junit:4.13.2")
    // 단위 테스트(JVM)에서 쓸 실제 org.json 구현(안드로이드 기기에는 내장)
    testImplementation("org.json:json:20240303")
    // 화면(Activity)·서비스·알림 코드를 JVM 에서 실행해 보는 시험
    testImplementation("org.robolectric:robolectric:4.14.1")
}
