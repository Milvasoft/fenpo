plugins {
    alias(libs.plugins.fenpo.android.feature)
}

android {
    namespace = "com.fenpo.android.feature.notes"
}

dependencies {
    implementation(project(":core:connection"))
}
