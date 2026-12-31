plugins {
    alias(libs.plugins.fenpo.jvm.library)
}

dependencies {
    api(project(":core:protocol"))
    api(project(":core:transport"))
    api(project(":core:pairing"))

    testImplementation(testFixtures(project(":core:transport")))
}
