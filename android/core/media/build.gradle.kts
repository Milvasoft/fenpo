plugins {
    alias(libs.plugins.fenpo.android.library)
    alias(libs.plugins.fenpo.android.compose)
    alias(libs.plugins.fenpo.hilt)
}

android {
    namespace = "com.fenpo.android.core.media"
}

dependencies {
    api(project(":core:connection"))
    implementation(project(":core:designsystem"))
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.core.ktx)

    testImplementation(testFixtures(project(":core:transport")))
    testImplementation(libs.robolectric)
    testImplementation(libs.androidx.test.ext.junit)
}
