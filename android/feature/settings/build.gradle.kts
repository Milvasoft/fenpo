plugins {
    alias(libs.plugins.fenpo.android.feature)
}

android {
    namespace = "com.fenpo.android.feature.settings"
}

dependencies {
    implementation(project(":core:connection"))
    implementation(libs.zxing.core)
}
