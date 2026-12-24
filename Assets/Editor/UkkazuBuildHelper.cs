// Menu bantu di Unity Editor: Ukkazu > Siapkan Project Android / Build APK Tes.
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace UkkazuMonsterAR.EditorTools
{
    public static class UkkazuBuildHelper
    {
        [MenuItem("Ukkazu/Siapkan Project Android")]
        public static void Prepare()
        {
            PlayerSettings.companyName = "Ukkazu Studio";
            PlayerSettings.productName = "Ukkazu Monster Hunter AR";
            PlayerSettings.SetApplicationIdentifier(
                NamedBuildTarget.Android, "id.ukkazu.monsterar");
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.Android.forceInternetPermission = true;
            // Pastikan FBX monster terimpor ulang sebagai animasi Legacy
            // (lihat MonsterImportPostprocessor) sebelum build.
            foreach (string fbx in new[]
            {
                "Assets/Resources/Monsters/Guntur_Yeti.fbx",
                "Assets/Resources/Monsters/Kilat_Crab.fbx",
                "Assets/Resources/Monsters/Senja_Bat.fbx",
                "Assets/Resources/Monsters/Bara_Dragon.fbx",
            })
                AssetDatabase.ImportAsset(fbx,
                    ImportAssetOptions.ForceUpdate);
            EditorUserBuildSettings.SwitchActiveBuildTarget(
                BuildTargetGroup.Android, BuildTarget.Android);
            AssetDatabase.SaveAssets();
            Debug.Log("Ukkazu: project siap. Colok HP (USB debugging), " +
                      "lalu menu Ukkazu > Build APK Tes, atau File > Build And Run.");
            EditorUtility.DisplayDialog("Ukkazu Monster Hunter AR",
                "Project siap untuk Android (landscape, min API 26 (Android 8.0+), izin internet).\n\n" +
                "Berikutnya: colok HP dengan USB debugging, lalu " +
                "Ukkazu > Build APK Tes, atau File > Build And Run.",
                "OK");
        }

        [MenuItem("Ukkazu/Build APK Tes")]
        public static void BuildApk()
        {
            Prepare();
            string path = EditorUtility.SaveFilePanel(
                "Simpan APK Ukkazu Monster Hunter AR", "", "UkkazuMonsterAR", "apk");
            if (string.IsNullOrEmpty(path)) return;
            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Main.unity" },
                locationPathName = path,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };
            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result == BuildResult.Succeeded)
                EditorUtility.DisplayDialog("Build berhasil",
                    "APK jadi di:\n" + path +
                    "\n\nKirim ke HP dan install untuk tes.", "OK");
            else
                EditorUtility.DisplayDialog("Build gagal",
                    "Lihat Console untuk error-nya, kirim screenshot ke Muse.", "OK");
        }
    }
}
#endif
