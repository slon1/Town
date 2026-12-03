using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using ZombieCity.City;
using ZombieCity.City.Core;

namespace ZombieCity.City.EditorTools
{
    /// <summary>ADR-005 §5 — каталог Exports/, имена файлов, Native PNG, строка Console.</summary>
    public static class LayerExporter
    {
        public const int MaxExportSide = 4096;
        const string ExportsDirName = "Exports";

        public static string ProjectRoot =>
            Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        public static string GetExportDirectory(CityBakeAsset bake)
        {
            if (bake == null)
            {
                throw new ArgumentNullException(nameof(bake));
            }

            string dir = Path.Combine(ProjectRoot, ExportsDirName, bake.name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static string LayerFileStem(LayersViewerWindow.LayerKind layer) => layer switch
        {
            LayersViewerWindow.LayerKind.Access => "access",
            LayersViewerWindow.LayerKind.Flags => "flags",
            LayersViewerWindow.LayerKind.BuildingId => "buildingid",
            LayersViewerWindow.LayerKind.ComponentsPedestrian => "components_pedestrian",
            LayersViewerWindow.LayerKind.ComponentsZombie => "components_zombie",
            _ => "access"
        };

        public static string NativeSizeTag(int pxPerCell) => FormattableString.Invariant($"native{pxPerCell}px");

        public static string BuildSizeTag(LayerExportSizeSettings settings) =>
            settings.useNative
                ? NativeSizeTag(settings.nativePxPerCell)
                : settings.presetSize.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static string BuildLayerFileName(string layerStem, string overlaySuffix, string sizeTag)
        {
            if (string.IsNullOrEmpty(overlaySuffix))
            {
                return FormattableString.Invariant($"{layerStem}_{sizeTag}.png");
            }

            return FormattableString.Invariant($"{layerStem}_{overlaySuffix}_{sizeTag}.png");
        }

        public static string BuildVisibleAreaFileName(
            string layerStem,
            string overlaySuffix,
            int i0,
            int j0,
            int cellW,
            int cellH,
            string sizeTag)
        {
            string core = FormattableString.Invariant(
                $"{layerStem}_view_x{i0}_z{j0}_{cellW}x{cellH}cells");
            if (string.IsNullOrEmpty(overlaySuffix))
            {
                return FormattableString.Invariant($"{core}_{sizeTag}.png");
            }

            return FormattableString.Invariant($"{core}_{overlaySuffix}_{sizeTag}.png");
        }

        /// <summary>Суффикс оверлеев ADR-003 §5.1: railroad, unmarked, crosswalk, gate, tram, bridge.</summary>
        public static string BuildOverlaySuffix(LayersViewerWindow.OverlayEnable ov)
        {
            var tags = new List<string>(6);
            if (ov.roadRail)
            {
                tags.Add("railroad");
            }

            if (ov.unmarked)
            {
                tags.Add("unmarked");
            }

            if (ov.crosswalk)
            {
                tags.Add("crosswalk");
            }

            if (ov.gatePassage)
            {
                tags.Add("gate");
            }

            if (ov.tram)
            {
                tags.Add("tram");
            }

            if (ov.bridge)
            {
                tags.Add("bridge");
            }

            return tags.Count == 0 ? string.Empty : string.Join("-", tags);
        }

        public static bool TryGetNativePixelSize(int cellW, int cellH, int pxPerCell, out int outW, out int outH)
        {
            outW = Math.Max(0, cellW) * Math.Max(1, pxPerCell);
            outH = Math.Max(0, cellH) * Math.Max(1, pxPerCell);
            return outW <= MaxExportSide && outH <= MaxExportSide && outW > 0 && outH > 0;
        }

        public static string DescribeNativeLimit(int pixelW, int pixelH)
        {
            int longest = Math.Max(pixelW, pixelH);
            return FormattableString.Invariant(
                $"Экспорт Native: {pixelW}×{pixelH} px превышает лимит {MaxExportSide} (длинная сторона {longest}). Уменьшите px/cell или выберите пресет Size.");
        }

        public static bool TryGetVisibleCellRect(
            Rect view,
            Vector2 pan,
            float zoom,
            int gridW,
            int gridH,
            out int i0,
            out int j0,
            out int cellW,
            out int cellH)
        {
            i0 = j0 = cellW = cellH = 0;
            if (zoom <= 0f || view.width < 1f || view.height < 1f || gridW <= 0 || gridH <= 0)
            {
                return false;
            }

            float visL = Mathf.Max(0f, pan.x);
            float visR = Mathf.Min(view.width, pan.x + gridW * zoom);
            float visT = Mathf.Max(0f, pan.y);
            float visB = Mathf.Min(view.height, pan.y + gridH * zoom);
            if (visR - visL < 0.5f || visB - visT < 0.5f)
            {
                return false;
            }

            int iLo = CellIFromViewX(visL, pan.x, zoom);
            int iHi = CellIFromViewX(visR - 0.001f, pan.x, zoom);
            int jTop = CellJFromViewY(visT, pan.y, zoom, gridH);
            int jBot = CellJFromViewY(visB - 0.001f, pan.y, zoom, gridH);
            i0 = Mathf.Clamp(Mathf.Min(iLo, iHi), 0, gridW - 1);
            int i1 = Mathf.Clamp(Mathf.Max(iLo, iHi), 0, gridW - 1);
            j0 = Mathf.Clamp(Mathf.Min(jBot, jTop), 0, gridH - 1);
            int j1 = Mathf.Clamp(Mathf.Max(jBot, jTop), 0, gridH - 1);
            cellW = i1 - i0 + 1;
            cellH = j1 - j0 + 1;
            return cellW > 0 && cellH > 0;
        }

        static int CellIFromViewX(float viewX, float panX, float zoom) => Mathf.FloorToInt((viewX - panX) / zoom);

        static int CellJFromViewY(float viewY, float panY, float zoom, int gridH) =>
            Mathf.FloorToInt((gridH * zoom - (viewY - panY)) / zoom);

        public static string ExportLayerRegion(
            CityBakeAsset bake,
            LayersViewerWindow.LayerKind layer,
            CityOverlay overlays,
            AccessConnectivity.Report pedReport,
            AccessConnectivity.Report zomReport,
            int i0,
            int j0,
            int cellW,
            int cellH,
            LayerExportSizeSettings settings,
            string absolutePath)
        {
            var layerPixels = new Color32[bake.w * bake.h];
            LayerViewerComposition.FillLayerPixels(bake, layer, overlays, pedReport, zomReport, layerPixels);
            LayerExportResampler.Render(
                layerPixels, bake.w, bake.h, i0, j0, cellW, cellH, bake.cell, settings,
                out Color32[] outPixels, out int outW, out int outH, out float metersPerPixel, out float offsetX, out float offsetY);
            FlipRasterNorthUpInPlace(outPixels, outW, outH, offsetX, offsetY, settings.squareCanvas);
            WritePng(absolutePath, outW, outH, outPixels);
            LogExport(bake, absolutePath, outW, outH, metersPerPixel, offsetX, offsetY);
            return absolutePath;
        }

        public static string ExportNativeRegion(
            CityBakeAsset bake,
            LayersViewerWindow.LayerKind layer,
            CityOverlay overlays,
            AccessConnectivity.Report pedReport,
            AccessConnectivity.Report zomReport,
            int i0,
            int j0,
            int cellW,
            int cellH,
            int pxPerCell,
            string absolutePath)
        {
            var settings = new LayerExportSizeSettings
            {
                useNative = true,
                nativePxPerCell = pxPerCell
            };
            return ExportLayerRegion(bake, layer, overlays, pedReport, zomReport, i0, j0, cellW, cellH, settings, absolutePath);
        }

        public static void UpscaleRegion(
            Color32[] src,
            int gridW,
            int gridH,
            int i0,
            int j0,
            int cellW,
            int cellH,
            int pxPerCell,
            Color32[] dst)
        {
            int outW = cellW * pxPerCell;
            for (int j = 0; j < cellH; j++)
            {
                int srcJ = j0 + j;
                for (int i = 0; i < cellW; i++)
                {
                    Color32 c = src[(i0 + i) + srcJ * gridW];
                    int ox = i * pxPerCell;
                    int oy = j * pxPerCell;
                    for (int dy = 0; dy < pxPerCell; dy++)
                    {
                        int row = (oy + dy) * outW;
                        for (int dx = 0; dx < pxPerCell; dx++)
                        {
                            dst[row + ox + dx] = c;
                        }
                    }
                }
            }
        }

        /// <summary>Сетка j=0 север → верх PNG (SetPixels32: y=0 низ картинки).</summary>
        public static void WritePngFromGridColors(string absolutePath, int w, int h, Color32[] gridOrderPixels)
        {
            var buf = new Color32[gridOrderPixels.Length];
            Array.Copy(gridOrderPixels, buf, buf.Length);
            VerticalFlipInPlace(buf, w, h);
            WritePng(absolutePath, w, h, buf);
        }

        /// <summary>Переворот только полосы карты: j=0 север → верх PNG (PIL y=0 = GetPixel y=h-1).</summary>
        public static void FlipRasterNorthUpInPlace(
            Color32[] pixels,
            int w,
            int h,
            float offsetX,
            float offsetY,
            bool squareCanvas)
        {
            int y0 = Mathf.Clamp(Mathf.RoundToInt(offsetY), 0, h);
            int y1 = h;
            if (squareCanvas && offsetX >= 0f && offsetY >= 0f)
            {
                int contentH = Mathf.RoundToInt(h - 2f * offsetY);
                int contentW = Mathf.RoundToInt(w - 2f * offsetX);
                if (contentH > 0 && contentW > 0 && contentH <= h && contentW <= w)
                {
                    y0 = Mathf.Clamp(Mathf.RoundToInt(offsetY), 0, h - 1);
                    y1 = Mathf.Min(h, y0 + contentH);
                }
            }

            int count = y1 - y0;
            if (count < 2)
            {
                VerticalFlipRows(pixels, w, h, 0, h);
                return;
            }

            VerticalFlipRows(pixels, w, h, y0, y1);
        }

        static void VerticalFlipRows(Color32[] pixels, int w, int h, int y0, int y1)
        {
            int span = y1 - y0;
            int half = span / 2;
            var row = new Color32[w];
            for (int j = 0; j < half; j++)
            {
                int top = (y1 - 1 - j) * w;
                int bot = (y0 + j) * w;
                Array.Copy(pixels, top, row, 0, w);
                Array.Copy(pixels, bot, pixels, top, w);
                Array.Copy(row, 0, pixels, bot, w);
            }
        }

        public static void VerticalFlipInPlace(Color32[] pixels, int w, int h)
        {
            VerticalFlipRows(pixels, w, h, 0, h);
        }

        public static void WritePng(string absolutePath, int w, int h, Color32[] pixels)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            File.WriteAllBytes(absolutePath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        public static void LogExport(
            CityBakeAsset bake,
            string path,
            int w,
            int h,
            float metersPerPixel,
            float offsetX,
            float offsetY)
        {
            var sb = new StringBuilder();
            sb.Append("[City] Layers export: ").Append(path).Append(' ').Append(w).Append('×').Append(h)
                .Append(" px  scale=").Append(metersPerPixel.ToString("G4", System.Globalization.CultureInfo.InvariantCulture))
                .Append(" offset=(").Append(offsetX.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
                .Append(',').Append(offsetY.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
                .Append(") px  accessHash=0x").Append(bake.accessHash.ToString("X16"))
                .Append(" dataHash=0x").Append(bake.dataHash.ToString("X16"));
            Debug.Log(sb.ToString());
        }
    }
}