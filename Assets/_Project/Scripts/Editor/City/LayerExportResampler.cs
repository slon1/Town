using System;
using UnityEngine;

namespace ZombieCity.City.EditorTools
{
    public enum LayerExportResampleMode
    {
        Nearest,
        Average
    }

    public struct LayerExportSizeSettings
    {
        public bool useNative;
        public int nativePxPerCell;
        public int presetSize;
        public bool squareCanvas;
        public LayerExportResampleMode resample;
    }

    public static class LayerExportResampler
    {
        public static readonly int[] PresetSizes = { 64, 128, 256, 512, 1024, 2048, 4096 };

        public static void Render(
            Color32[] gridColors,
            int gridW,
            int gridH,
            int i0,
            int j0,
            int cellW,
            int cellH,
            float cellMeters,
            LayerExportSizeSettings settings,
            out Color32[] pixels,
            out int outW,
            out int outH,
            out float metersPerPixel,
            out float offsetX,
            out float offsetY,
            out int contentW,
            out int contentH)
        {
            var region = new Color32[cellW * cellH];
            for (int j = 0; j < cellH; j++)
            {
                int srcJ = j0 + j;
                for (int i = 0; i < cellW; i++)
                {
                    region[i + j * cellW] = gridColors[(i0 + i) + srcJ * gridW];
                }
            }

            if (settings.useNative)
            {
                int px = Math.Max(1, settings.nativePxPerCell);
                outW = cellW * px;
                outH = cellH * px;
                pixels = new Color32[outW * outH];
                LayerExporter.UpscaleRegion(gridColors, gridW, gridH, i0, j0, cellW, cellH, px, pixels);
                metersPerPixel = cellMeters / px;
                offsetX = offsetY = 0f;
                contentW = outW;
                contentH = outH;
                return;
            }

            int preset = Mathf.Clamp(settings.presetSize, PresetSizes[0], PresetSizes[PresetSizes.Length - 1]);
            ComputeContentSize(cellW, cellH, preset, settings.squareCanvas, out contentW, out contentH, out outW, out outH);
            var content = new Color32[contentW * contentH];
            bool upsampling = contentW > cellW || contentH > cellH;
            if (settings.resample == LayerExportResampleMode.Average && !upsampling)
            {
                ResampleAverage(region, cellW, cellH, content, contentW, contentH);
            }
            else
            {
                ResampleNearest(region, cellW, cellH, content, contentW, contentH);
            }

            float regionMetersW = cellW * cellMeters;
            metersPerPixel = regionMetersW / contentW;
            if (settings.squareCanvas)
            {
                pixels = new Color32[outW * outH];
                int destX = (outW - contentW) / 2;
                int destY = (outH - contentH) / 2;
                offsetX = destX;
                offsetY = destY;
                Blit(content, contentW, contentH, pixels, outW, outH, destX, destY);
            }
            else
            {
                pixels = content;
                offsetX = offsetY = 0f;
            }
        }

        public static void ComputeContentSize(
            int cellW,
            int cellH,
            int preset,
            bool squareCanvas,
            out int contentW,
            out int contentH,
            out int fileW,
            out int fileH)
        {
            if (cellW <= 0 || cellH <= 0)
            {
                contentW = contentH = fileW = fileH = preset;
                return;
            }

            if (cellW >= cellH)
            {
                contentW = preset;
                contentH = Mathf.Max(1, Mathf.RoundToInt(preset * (float)cellH / cellW));
            }
            else
            {
                contentH = preset;
                contentW = Mathf.Max(1, Mathf.RoundToInt(preset * (float)cellW / cellH));
            }

            if (squareCanvas)
            {
                fileW = fileH = preset;
            }
            else
            {
                fileW = contentW;
                fileH = contentH;
            }
        }

        static void ResampleNearest(Color32[] src, int srcW, int srcH, Color32[] dst, int dstW, int dstH)
        {
            for (int j = 0; j < dstH; j++)
            {
                int sj = Mathf.Min(srcH - 1, (int)((j + 0.5f) * srcH / dstH));
                for (int i = 0; i < dstW; i++)
                {
                    int si = Mathf.Min(srcW - 1, (int)((i + 0.5f) * srcW / dstW));
                    dst[i + j * dstW] = src[si + sj * srcW];
                }
            }
        }

        static void ResampleAverage(Color32[] src, int srcW, int srcH, Color32[] dst, int dstW, int dstH)
        {
            for (int j = 0; j < dstH; j++)
            {
                float v0 = j * (float)srcH / dstH;
                float v1 = (j + 1f) * srcH / dstH;
                int jMin = Mathf.Clamp(Mathf.FloorToInt(v0), 0, srcH - 1);
                int jMax = Mathf.Clamp(Mathf.CeilToInt(v1) - 1, jMin, srcH - 1);
                for (int i = 0; i < dstW; i++)
                {
                    float u0 = i * (float)srcW / dstW;
                    float u1 = (i + 1f) * srcW / dstW;
                    int iMin = Mathf.Clamp(Mathf.FloorToInt(u0), 0, srcW - 1);
                    int iMax = Mathf.Clamp(Mathf.CeilToInt(u1) - 1, iMin, srcW - 1);
                    int count = 0;
                    int r = 0, g = 0, b = 0;
                    for (int sj = jMin; sj <= jMax; sj++)
                    {
                        for (int si = iMin; si <= iMax; si++)
                        {
                            Color32 c = src[si + sj * srcW];
                            r += c.r;
                            g += c.g;
                            b += c.b;
                            count++;
                        }
                    }

                    if (count == 0)
                    {
                        dst[i + j * dstW] = new Color32(0, 0, 0, 0);
                    }
                    else
                    {
                        dst[i + j * dstW] = new Color32(
                            (byte)(r / count),
                            (byte)(g / count),
                            (byte)(b / count),
                            255);
                    }
                }
            }
        }

        static void Blit(
            Color32[] src,
            int srcW,
            int srcH,
            Color32[] dst,
            int dstW,
            int dstH,
            int destX,
            int destY)
        {
            for (int y = 0; y < dstH; y++)
            {
                for (int x = 0; x < dstW; x++)
                {
                    dst[x + y * dstW] = new Color32(0, 0, 0, 0);
                }
            }

            for (int j = 0; j < srcH; j++)
            {
                int dy = destY + j;
                if (dy < 0 || dy >= dstH)
                {
                    continue;
                }

                for (int i = 0; i < srcW; i++)
                {
                    int dx = destX + i;
                    if (dx < 0 || dx >= dstW)
                    {
                        continue;
                    }

                    dst[dx + dy * dstW] = src[i + j * srcW];
                }
            }
        }
    }
}