// FBX monster Quaternius diimpor sebagai animasi Legacy supaya klip
// Walk/Flying bisa diputar dari kode lewat komponen Animation, tanpa
// menyusun Animator Controller manual.
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace UkkazuMonsterAR.EditorTools
{
    public class MonsterImportPostprocessor : AssetPostprocessor
    {
        void OnPreprocessModel()
        {
            if (!assetPath.Contains("Resources/Monsters/")) return;
            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Legacy;
            importer.importAnimation = true;
            importer.importCameras = false;
            importer.importLights = false;
            Debug.Log("Ukkazu: impor monster Legacy " + assetPath);
        }
    }
}
#endif
