package com.fenpo.android.buildlogic

import org.gradle.api.Project
import org.gradle.api.tasks.ClasspathNormalizer
import org.gradle.api.tasks.Internal
import org.gradle.api.tasks.testing.Test
import org.gradle.process.CommandLineArgumentProvider
import java.io.File
import java.util.Properties

/**
 * Lets Gradle fetch the Android versions Robolectric runs tests on. By itself Robolectric downloads them while
 * the first test starts: one failed request then fails that test, and nothing keeps the files for the next CI run.
 * Gradle asks again when the server does not answer, and they are in its cache like every other dependency.
 */
internal fun Project.provideRobolectricAndroid() {
    // Apart from each other: within one configuration Gradle keeps only the newer version.
    val android =
        listOf("tested", "newest").map { which ->
            val alias = "robolectric-android-$which"
            configurations.create("robolectricAndroid${which.replaceFirstChar(Char::uppercase)}") {
                isCanBeConsumed = false
                isTransitive = false
                dependencies.add(project.dependencies.create(libs.library(alias).get()))
            }
        }
    tasks.withType(Test::class.java).configureEach {
        val jars = project.files(android)
        val paths = File(temporaryDir, "robolectric-deps.properties")
        inputs.files(jars).withPropertyName("robolectricAndroidJars").withNormalizer(ClasspathNormalizer::class.java)
        jvmArgumentProviders.add(RobolectricPaths(paths))
        doFirst {
            val known = Properties()
            jars.forEach { jar ->
                val version = jar.name.removePrefix("$ANDROID_ALL-").removeSuffix(".jar")
                known["org.robolectric:$ANDROID_ALL:$version"] = jar.absolutePath
            }
            paths.outputStream().use { known.store(it, null) }
        }
    }
}

/** Tells Robolectric where its files are; the place itself says nothing about the result of a test. */
private class RobolectricPaths(
    @get:Internal val file: File,
) : CommandLineArgumentProvider {
    override fun asArguments() = listOf("-Drobolectric-deps.properties=${file.absolutePath}")
}

private const val ANDROID_ALL = "android-all-instrumented"
