using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Asl.Editor
{
    /// <summary>
    /// Builds zipped tester copies of the demo for macOS and Windows, each with a "How to run" note.
    /// Runs from the ASL menu, or when Temp/asl_build exists (contents: mac, win or both).
    /// Output: Builds/testers/CopyCatDemo-macOS.zip and CopyCatDemo-Windows.zip; report in Logs/asl_build.txt.
    /// </summary>
    [InitializeOnLoad]
    static class AslBuild
    {
        const string TriggerPath = "Temp/asl_build";
        const string ReportPath = "Logs/asl_build.txt";
        const string OutputRoot = "Builds/testers";
        const string AppName = "CopyCat ASL Demo";
        const string CameraReason = "CopyCat recognizes ASL signs from your webcam. Video stays on this computer.";

        static AslBuild()
        {
            EditorApplication.update += () =>
            {
                if (!File.Exists(TriggerPath) || EditorApplication.isCompiling || EditorApplication.isUpdating
                    || EditorApplication.isPlayingOrWillChangePlaymode)
                    return;
                var which = File.ReadAllText(TriggerPath).Trim().ToLowerInvariant();
                File.Delete(TriggerPath);
                Run(which != "win", which != "mac", reveal: false);
            };
        }

        [MenuItem("ASL/Build for Testers/macOS")]
        static void BuildMac() => Run(true, false, reveal: true);

        [MenuItem("ASL/Build for Testers/Windows")]
        static void BuildWindows() => Run(false, true, reveal: true);

        [MenuItem("ASL/Build for Testers/macOS and Windows")]
        static void BuildBoth() => Run(true, true, reveal: true);

        static void Run(bool mac, bool windows, bool reveal)
        {
            var report = new StringBuilder();
            var previousTarget = EditorUserBuildSettings.activeBuildTarget;
            var ok = true;
            try
            {
                ApplyPlayerSettings();
                Directory.CreateDirectory(OutputRoot);
                if (mac)
                    ok &= BuildMacApp(report);
                if (windows)
                    ok &= BuildWindowsApp(report);
            }
            catch (Exception exception)
            {
                ok = false;
                report.AppendLine($"FAILED: {exception}");
                Debug.LogException(exception);
            }
            finally
            {
                if (EditorUserBuildSettings.activeBuildTarget != previousTarget)
                    EditorUserBuildSettings.SwitchActiveBuildTarget(BuildPipeline.GetBuildTargetGroup(previousTarget), previousTarget);
            }

            report.AppendLine(ok ? "RESULT: succeeded" : "RESULT: failed");
            Directory.CreateDirectory("Logs");
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log($"[AslBuild]\n{report}");
            if (reveal && ok)
                EditorUtility.RevealInFinder(Path.GetFullPath(OutputRoot));
        }

        static void ApplyPlayerSettings()
        {
            PlayerSettings.companyName = "CopyCat Demo";
            PlayerSettings.productName = AppName;
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Standalone, "com.copycatdemo.asl");
            // The macOS "Camera Usage Description" is the shared cameraUsageDescription field, which the
            // iOS API doesn't write in this Unity version, so set it on the serialized settings directly.
            var settings = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings"));
            settings.FindProperty("cameraUsageDescription").stringValue = CameraReason;
            settings.ApplyModifiedPropertiesWithoutUndo();
            if (PlayerSettings.iOS.cameraUsageDescription.Length == 0)
                PlayerSettings.iOS.cameraUsageDescription = CameraReason;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 800;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            AssetDatabase.SaveAssets();
        }

        static string[] Scenes()
        {
            var scenes = Array.FindAll(EditorBuildSettings.scenes, s => s.enabled);
            if (scenes.Length == 0)
                throw new InvalidOperationException("No enabled scenes in Build Settings.");
            return Array.ConvertAll(scenes, s => s.path);
        }

        static bool BuildMacApp(StringBuilder report)
        {
            // Apple silicon + Intel in one app.
            EditorUserBuildSettings.SetPlatformSettings("Standalone", "OSXUniversal", "Architecture", "x64ARM64");
            var folder = Path.Combine(OutputRoot, "macOS");
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
            var app = Path.Combine(folder, AppName + ".app");

            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = Scenes(),
                locationPathName = app,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.None,
            });
            report.AppendLine($"macOS build: {result.summary.result}, {result.summary.totalSize / (1024 * 1024)} MB, {result.summary.totalErrors} errors");
            if (result.summary.result != BuildResult.Succeeded || !Directory.Exists(app))
                return false;

            // macOS refuses camera access to apps without NSCameraUsageDescription.
            var plist = Path.Combine(app, "Contents", "Info.plist");
            var text = File.ReadAllText(plist);
            if (!text.Contains("NSCameraUsageDescription"))
            {
                var end = text.LastIndexOf("</dict>", StringComparison.Ordinal);
                text = text.Insert(end, $"\t<key>NSCameraUsageDescription</key>\n\t<string>{CameraReason}</string>\n");
                File.WriteAllText(plist, text);
                report.AppendLine("  added NSCameraUsageDescription to Info.plist");
            }
            report.AppendLine($"  Info.plist camera description: {File.ReadAllText(plist).Contains("NSCameraUsageDescription")}");

            // Apple silicon needs at least an ad-hoc signature; re-sign after editing Info.plist.
            report.AppendLine("  codesign: " + Shell("codesign", $"--force --deep --sign - \"{app}\""));
            report.AppendLine("  verify:   " + Shell("codesign", $"--verify --deep --strict \"{app}\""));
            report.AppendLine("  arch:     " + Shell("lipo", $"-archs \"{Path.Combine(app, "Contents", "MacOS", AppName)}\""));

            File.WriteAllText(Path.Combine(folder, "How to run (Mac).txt"), MacGuide);
            return Zip(folder, Path.Combine(OutputRoot, "CopyCatDemo-macOS.zip"), report);
        }

        static bool BuildWindowsApp(StringBuilder report)
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
            {
                report.AppendLine("Windows build: skipped. Install \"Windows Build Support (Mono)\" for this Unity version in Unity Hub.");
                return false;
            }

            var folder = Path.Combine(OutputRoot, "Windows");
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
            var exe = Path.Combine(folder, AppName, "CopyCatDemo.exe");

            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = Scenes(),
                locationPathName = exe,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            report.AppendLine($"Windows build: {result.summary.result}, {result.summary.totalSize / (1024 * 1024)} MB, {result.summary.totalErrors} errors");
            // Unity can report success while its Windows packaging step failed (for example right after
            // installing the module, before an editor restart), so also require the .exe.
            if (result.summary.result != BuildResult.Succeeded || !File.Exists(exe))
            {
                report.AppendLine("  no .exe was produced. If Windows Build Support was just installed, restart Unity and build again.");
                return false;
            }

            var dll = Directory.GetFiles(Path.Combine(folder, AppName), "libtensorflowlite_c.dll", SearchOption.AllDirectories);
            report.AppendLine($"  TFLite DLL included: {dll.Length > 0}");
            File.WriteAllText(Path.Combine(folder, "How to run (Windows).txt"), WindowsGuide);
            return Zip(folder, Path.Combine(OutputRoot, "CopyCatDemo-Windows.zip"), report, macMetadata: false);
        }

        static bool Zip(string folder, string zip, StringBuilder report, bool macMetadata = true)
        {
            if (File.Exists(zip))
                File.Delete(zip);
            // ditto keeps the .app bundle's permissions and signature intact. Windows zips skip the
            // Mac-only "._" metadata files, which would only clutter the folder there.
            var flags = macMetadata ? "-c -k" : "-c -k --norsrc --noextattr --noacl";
            var output = Shell("ditto", $"{flags} \"{folder}\" \"{zip}\"");
            var ok = File.Exists(zip);
            report.AppendLine(ok ? $"  zip: {zip} ({new FileInfo(zip).Length / (1024 * 1024)} MB)" : $"  zip failed: {output}");
            return ok;
        }

        static string Shell(string file, string args)
        {
            using var process = Process.Start(new ProcessStartInfo(file, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? (output.Trim().Length > 0 ? output.Trim() : "ok") : $"exit {process.ExitCode}: {output.Trim()}";
        }

        const string Keys =
            "Using it\n" +
            "- Click through the welcome screens. On the camera screen, check that you're in frame, then press Next.\n" +
            "- Sign a word with your hands in view, then drop your hands to finish it. The word appears on screen.\n" +
            "- L switches between words and fingerspelled letters. Hold each letter still until it appears.\n" +
            "- Words: Space finishes a sign now, M mirrors the input.\n" +
            "- Letters: Space adds a space, Backspace deletes, R repeats the last letter, X clears.\n" +
            "- C switches camera. Esc goes back from recognition.\n\n" +
            "Tips: sit about an arm's length from the camera, with your face and both hands in view and good light.\n";

        const string MacGuide =
            "CopyCat ASL Demo for Mac (Apple silicon and Intel, macOS 12 or later)\n\n" +
            "First launch\n" +
            "1. Unzip and move \"CopyCat ASL Demo\" to Applications (or anywhere).\n" +
            "2. Double-click it. macOS will say it can't verify the developer, because this test build isn't signed by Apple.\n" +
            "3. Open System Settings > Privacy & Security, scroll down, and click \"Open Anyway\" next to CopyCat ASL Demo. Confirm.\n" +
            "   (On older macOS, right-click the app and choose Open instead.)\n" +
            "4. When it asks for camera access, click Allow.\n\n" +
            "If the camera stays black: System Settings > Privacy & Security > Camera, turn on CopyCat ASL Demo, then reopen it.\n" +
            "If macOS says the app is damaged: open Terminal and run\n" +
            "   xattr -cr \"/Applications/CopyCat ASL Demo.app\"\n" +
            "then open it again.\n\n" + Keys;

        const string WindowsGuide =
            "CopyCat ASL Demo for Windows (64-bit Windows 10 or 11)\n\n" +
            "First launch\n" +
            "1. Unzip the whole folder first. Running from inside the zip won't work.\n" +
            "2. Open the \"CopyCat ASL Demo\" folder and double-click CopyCatDemo.exe.\n" +
            "3. If Windows shows \"Windows protected your PC\", click More info, then Run anyway.\n" +
            "4. If the camera doesn't start, check Settings > Privacy & security > Camera and allow desktop apps.\n\n" + Keys;
    }
}
