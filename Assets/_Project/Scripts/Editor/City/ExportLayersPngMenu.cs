using System.IO;
using UnityEditor;
using UnityEngine;
using ZombieCity.City;
using ZombieCity.City.Core;

namespace ZombieCity.City.EditorTools
{
    public static class ExportLayersPngMenu
    {
        const string MenuPath = "ZombieCity/City/Export Layers PNG...";
        const string DefaultBake = "Assets/_Project/City/Baked/CityBake_map.asset";
        const string OutFlags = "DOC/reports/img/raster_flags.png";
        const string OutBuildings = "DOC/reports/img/raster_buildings.png";

        [MenuItem(MenuPath)]
        static void Export()
        {
            CityBakeAsset bake = AssetDatabase.LoadAssetAtPath<CityBakeAsset>(DefaultBake);
            if (bake == null)
            {
                Debug.LogWarning("[City] Export PNG: bake CityBake_map.asset first.");
                return;
            }

            Export(bake);
        }

        public static void Export(CityBakeAsset bake)
        {
            string flagsPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, OutFlags);
            string bldPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, OutBuildings);
            Directory.CreateDirectory(Path.GetDirectoryName(flagsPath));

            WriteLayerPng(bake, flagsPath, CityLayer.Flags);
            WriteLayerPng(bake, bldPath, CityLayer.BuildingId);
            Debug.Log($"[City] Exported PNG:\n  {OutFlags}\n  {OutBuildings}");
        }

        static void WriteLayerPng(CityBakeAsset bake, string path, CityLayer layer)
        {
            int w = bake.w;
            int h = bake.h;
            int count = w * h;
            var rgba = new uint[count];
            LayerComposer.Compose(
                w,
                h,
                bake.GetFlagsArray(),
                bake.GetBuildingIdArray(),
                bake.GetAccessArray(),
                layer,
                CityOverlay.None,
                rgba);

            var pixels = new Color32[count];
            for (int i = 0; i < count; i++)
            {
                pixels[i] = LayerViewerComposition.UintToColor32(rgba[i]);
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point
            };
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}