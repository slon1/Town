using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using ZombieCity.City;
using ZombieCity.City.Core;

namespace ZombieCity.City.EditorTools
{
    /// <summary>
    /// ADR-003 §5 / §5.1 — просмотр слоёв, оверлеи, экспорт кропов (TASK-005).
    /// </summary>
    public sealed class LayersViewerWindow : EditorWindow
    {
        public enum LayerKind
        {
            Access,
            Flags,
            BuildingId,
            ComponentsPedestrian,
            ComponentsZombie
        }

        const string DefaultBake = "Assets/_Project/City/Baked/CityBake_map.asset";
        const string DefaultModel = "Assets/_Project/City/Baked/CityModel_map.asset";
        const string ReportsImgDir = "DOC/reports/img";
        const string BakeNamePrefix = "CityBake_";
        const string ModelNamePrefix = "CityModel_";
        const float MinZoom = 0.01f;
        const float MaxZoom = 64f;
        const int MaxPreviewTexSide = 16384;
        const long PankeWaterwayOsmId = 28777932;
        const long CourtyardBuildingOsmId = 3583425;

        static string PrefsKeyBake => "ZombieCity.LayersViewerBakePath." + Application.dataPath.GetHashCode();

        [SerializeField] CityBakeAsset _bake;
        [SerializeField] CityModelAsset _cityModel;
        [SerializeField] LayerKind _layer = LayerKind.Access;

        [SerializeField] bool _ovRoadRail = true;
        [SerializeField] bool _ovUnmarked;
        [SerializeField] bool _ovCrosswalk = true;
        [SerializeField] bool _ovGatePassage;
        [SerializeField] bool _ovBridge = true;
        [SerializeField] bool _ovTram = true;

        Texture2D _tex;
        [SerializeField] float _zoom = 1f;
        [SerializeField] Vector2 _pan;
        int _hoverI = -1, _hoverJ = -1;
        double _lastCursorX;
        double _lastCursorZ;
        bool _hasCursorWorld;

        [SerializeField] float _cropCenterX;
        [SerializeField] float _cropCenterZ;
        [SerializeField] float _cropSizeM = 50f;
        [SerializeField] int _cropPxPerCell = 4;
        [SerializeField] bool _exportUseNativeSize;
        [SerializeField] int _exportPresetSize = 4096;
        [SerializeField] bool _exportSquareCanvas = true;
        [SerializeField] LayerExportResampleMode _exportResample = LayerExportResampleMode.Nearest;

        CrossingEntry[] _crossings = Array.Empty<CrossingEntry>();
        [SerializeField] int _crossingIndex;

        AccessConnectivity.Report _pedReport;
        AccessConnectivity.Report _zomReport;
        [SerializeField] int _islandMin = 200;

        bool _pendingFit;
        Rect _lastMapViewRect;

        static int s_batchExportDepth;

        static readonly LayerKind[] AllExportLayers =
        {
            LayerKind.Access,
            LayerKind.Flags,
            LayerKind.BuildingId,
            LayerKind.ComponentsPedestrian,
            LayerKind.ComponentsZombie
        };

        struct CrossingEntry
        {
            public long osmId;
            public double midX;
            public double midZ;
        }

        public struct OverlayEnable
        {
            public bool roadRail, unmarked, crosswalk, gatePassage, tram, bridge;

            public bool Any => roadRail || unmarked || crosswalk || gatePassage || tram || bridge;
        }

        OverlayEnable OverlayToggles => new OverlayEnable
        {
            roadRail = _ovRoadRail,
            unmarked = _ovUnmarked,
            crosswalk = _ovCrosswalk,
            gatePassage = _ovGatePassage,
            tram = _ovTram,
            bridge = _ovBridge
        };

        [MenuItem("ZombieCity/City/Layers Viewer")]
        public static void Open()
        {
            var w = GetWindow<LayersViewerWindow>("City Layers");
            w.minSize = new Vector2(720, 520);
            w.Show();
        }

        public static void OpenForTramReport()
        {
            var w = GetWindow<LayersViewerWindow>("City Layers");
            w.minSize = new Vector2(720, 520);
            w.PrepareForTramReport();
            w.Show();
        }

        public void PrepareForTramReport()
        {
            _layer = LayerKind.Access;
            _ovRoadRail = false;
            _ovUnmarked = false;
            _ovCrosswalk = false;
            _ovGatePassage = false;
            _ovTram = true;
            _ovBridge = false;
            Reload();
            RequestFit();
        }

        void OnEnable()
        {
            if (s_batchExportDepth > 0)
            {
                return;
            }

            if (_bake == null)
            {
                string bakePath = EditorPrefs.GetString(PrefsKeyBake, DefaultBake);
                _bake = AssetDatabase.LoadAssetAtPath<CityBakeAsset>(bakePath);
                if (_bake == null)
                {
                    _bake = AssetDatabase.LoadAssetAtPath<CityBakeAsset>(DefaultBake);
                }
            }

            if (_bake != null && _cityModel == null)
            {
                TryAssignModelFromBake();
            }
            else if (_cityModel == null)
            {
                _cityModel = AssetDatabase.LoadAssetAtPath<CityModelAsset>(DefaultModel);
            }

            ReloadCrossings();
            Reload();
            RequestFit();
        }

        void OnDisable()
        {
            DestroyTex();
        }

        bool HasModel => _cityModel != null && _cityModel.model != null;

        void ReloadCrossings()
        {
            if (!HasModel)
            {
                _crossings = Array.Empty<CrossingEntry>();
                _crossingIndex = 0;
                return;
            }

            Walkway[] walkways = _cityModel.model.walkways;
            if (walkways == null)
            {
                _crossings = Array.Empty<CrossingEntry>();
                return;
            }

            var list = new List<CrossingEntry>();
            for (int i = 0; i < walkways.Length; i++)
            {
                Walkway w = walkways[i];
                if (w == null || w.kind != WalkwayKind.Crossing || w.points == null || w.points.Length == 0)
                {
                    continue;
                }

                double sx = 0, sz = 0;
                for (int p = 0; p < w.points.Length; p++)
                {
                    sx += w.points[p].x;
                    sz += w.points[p].z;
                }

                list.Add(new CrossingEntry
                {
                    osmId = w.osmId,
                    midX = sx / w.points.Length,
                    midZ = sz / w.points.Length
                });
            }

            list.Sort((a, b) => a.osmId.CompareTo(b.osmId));
            _crossings = list.ToArray();
            _crossingIndex = Mathf.Clamp(_crossingIndex, 0, Math.Max(0, _crossings.Length - 1));
        }

        void Reload()
        {
            DestroyTex();
            _pedReport = null;
            _zomReport = null;
            if (_bake == null)
            {
                return;
            }

            if (_bake.access == null || _bake.access.Length != _bake.w * _bake.h)
            {
                _bake.RebuildAccessFromFlags();
            }

            var settings = AssetDatabase.LoadAssetAtPath<CityBakeSettings>(
                "Assets/_Project/City/Settings/CityBakeSettings.asset");
            _islandMin = settings?.config?.islandMinCells ?? 200;
            RebuildTexture();
        }

        void OnGUI()
        {
            DrawToolbar();
            DrawOverlayPanel();
            DrawExportCropPanel();

            Rect view = GUILayoutUtility.GetRect(position.width, 120f,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint)
            {
                _lastMapViewRect = view;
            }

            string bakeIssue = TryGetBakeDisplayIssue();
            if (bakeIssue != null)
            {
                EditorGUILayout.HelpBox(bakeIssue, MessageType.Warning);
                return;
            }

            if (_tex == null)
            {
                EditorGUILayout.HelpBox(
                    $"Не удалось создать текстуру превью для {_bake.name} ({_bake.w}×{_bake.h}).",
                    MessageType.Warning);
                return;
            }

            if (_pendingFit && Event.current.type == EventType.Repaint)
            {
                FitToView(view);
                _pendingFit = false;
            }

            HandleViewInput(view);
            DrawMap(view);
            DrawTooltip(view);
        }

        void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var newBake = (CityBakeAsset)EditorGUILayout.ObjectField(_bake, typeof(CityBakeAsset), false, GUILayout.Width(220));
            if (newBake != _bake)
            {
                _bake = newBake;
                SaveBakePathPrefs();
                TryAssignModelFromBake();
                ReloadCrossings();
                Reload();
                RequestFit();
            }

            var newLayer = (LayerKind)EditorGUILayout.EnumPopup(_layer, GUILayout.Width(140));
            if (newLayer != _layer)
            {
                _layer = newLayer;
                RebuildTexture();
            }

            if (GUILayout.Button("Reload", EditorStyles.toolbarButton, GUILayout.Width(52)))
            {
                Reload();
                RequestFit();
            }

            if (GUILayout.Button("Fit", EditorStyles.toolbarButton, GUILayout.Width(36)))
            {
                RequestFit();
                Repaint();
            }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        void DrawOverlayPanel()
        {
            EditorGUILayout.LabelField("Overlays", EditorStyles.miniBoldLabel);
            bool changed = false;
            float innerW = Mathf.Max(320f, position.width - 12f);
            if (innerW < 680f)
            {
                EditorGUILayout.BeginHorizontal();
                changed |= OverlayToggle(ref _ovRoadRail, "Road|Rail");
                changed |= OverlayToggle(ref _ovUnmarked, "Unmarked");
                changed |= OverlayToggle(ref _ovCrosswalk, "Crosswalk");
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                changed |= OverlayToggle(ref _ovGatePassage, "Gate/Pass");
                changed |= OverlayToggle(ref _ovTram, "Tram");
                changed |= OverlayToggle(ref _ovBridge, "Bridge");
                EditorGUILayout.EndHorizontal();
            }
            else
            {
                EditorGUILayout.BeginHorizontal();
                changed |= OverlayToggle(ref _ovRoadRail, "Road|Rail");
                changed |= OverlayToggle(ref _ovUnmarked, "Unmarked");
                changed |= OverlayToggle(ref _ovCrosswalk, "Crosswalk");
                changed |= OverlayToggle(ref _ovGatePassage, "Gate/Pass");
                changed |= OverlayToggle(ref _ovTram, "Tram");
                changed |= OverlayToggle(ref _ovBridge, "Bridge");
                EditorGUILayout.EndHorizontal();
            }

            if (changed)
            {
                RebuildTexture();
            }
        }

        static bool OverlayToggle(ref bool value, string label)
        {
            var content = new GUIContent(label);
            float w = GUI.skin.toggle.CalcSize(content).x + 6f;
            bool n = EditorGUILayout.ToggleLeft(label, value, GUILayout.Width(w));
            if (n == value)
            {
                return false;
            }

            value = n;
            return true;
        }

        void DrawExportCropPanel()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            DrawLayerExportPanel();

            EditorGUILayout.LabelField("Export crop", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            _cropCenterX = EditorGUILayout.FloatField("Center X", _cropCenterX, GUILayout.MinWidth(72));
            _cropCenterZ = EditorGUILayout.FloatField("Center Z", _cropCenterZ, GUILayout.MinWidth(72));
            _cropSizeM = EditorGUILayout.FloatField("Size m", _cropSizeM, GUILayout.MinWidth(56));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            _cropPxPerCell = EditorGUILayout.IntSlider("px/cell", _cropPxPerCell, 1, 8);
            if (GUILayout.Button("Center on cursor", GUILayout.Width(118)) && _hasCursorWorld)
            {
                _cropCenterX = (float)_lastCursorX;
                _cropCenterZ = (float)_lastCursorZ;
            }

            string cropBlock = TryGetParametricCropBlockReason();
            if (cropBlock != null)
            {
                EditorGUILayout.HelpBox(cropBlock, MessageType.Info);
            }

            GUI.enabled = cropBlock == null && _bake != null;
            if (GUILayout.Button("Export PNG", GUILayout.Width(88)))
            {
                ExportParametricCrop();
            }

            GUI.enabled = true;

            EditorGUILayout.EndHorizontal();

            var newModel = (CityModelAsset)EditorGUILayout.ObjectField(
                "CityModel", _cityModel, typeof(CityModelAsset), false);
            if (newModel != _cityModel)
            {
                _cityModel = newModel;
                ReloadCrossings();
            }

            bool mapBake = IsMapDistrictBake(_bake);
            if (mapBake)
            {
                EditorGUILayout.BeginHorizontal();
                GUI.enabled = HasModel;
                if (GUILayout.Button("Панке / Osloer", GUILayout.ExpandWidth(true)))
                {
                    if (TryGetPankeCenter(out double x, out double z))
                    {
                        ExportNamedCrop("crop_panke_osloer.png", x, z);
                    }
                }

                if (GUILayout.Button("Prinzenallee (88;49)", GUILayout.ExpandWidth(true)))
                {
                    ExportNamedCrop("crop_prinzenallee_88_49.png", 88, 49);
                }

                GUI.enabled = _bake != null;
                if (GUILayout.Button("Двор 3583425", GUILayout.ExpandWidth(true)))
                {
                    BuildingCenterWorld(_bake, CourtyardBuildingOsmId, out double x, out double z);
                    ExportNamedCrop("crop_courtyard_3583425.png", x, z);
                }

                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.BeginHorizontal();
            GUI.enabled = HasModel && _crossings.Length > 0;
            var crossingLabels = new string[_crossings.Length];
            for (int i = 0; i < _crossings.Length; i++)
            {
                crossingLabels[i] = _crossings[i].osmId.ToString(CultureInfo.InvariantCulture);
            }

            _crossingIndex = EditorGUILayout.Popup("Переход osmId", _crossingIndex, crossingLabels, GUILayout.MinWidth(160));
            if (GUILayout.Button("Export crossing", GUILayout.Width(112)) && _crossings.Length > 0)
            {
                var e = _crossings[_crossingIndex];
                ExportNamedCrop($"crop_crossing_{e.osmId}.png", e.midX, e.midZ);
            }

            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            if (!HasModel)
            {
                EditorGUILayout.LabelField("(переходы и пресеты map требуют CityModel)", EditorStyles.miniLabel);
            }

            EditorGUILayout.EndVertical();
        }

        void DrawLayerExportPanel()
        {
            EditorGUILayout.LabelField("Export layers", EditorStyles.boldLabel);
            DrawExportSizeControls();

            if (_exportResample == LayerExportResampleMode.Average &&
                (_layer == LayerKind.Flags || _layer == LayerKind.BuildingId
                    || _layer == LayerKind.ComponentsPedestrian || _layer == LayerKind.ComponentsZombie))
            {
                EditorGUILayout.HelpBox(
                    "Average усредняет цвета клеток — для Flags, BuildingId и Components* это даёт «грязные» оттенки; для обзора используйте Nearest.",
                    MessageType.Info);
            }

            string fullBlock = GetFullLayerExportBlockReason();
            string visibleBlock = GetVisibleAreaExportBlockReason();
            if (fullBlock != null)
            {
                EditorGUILayout.HelpBox(fullBlock, MessageType.Info);
            }

            if (visibleBlock != null)
            {
                EditorGUILayout.HelpBox(visibleBlock, MessageType.Info);
            }

            EditorGUILayout.BeginHorizontal();
            bool canFull = fullBlock == null && _bake != null;
            GUI.enabled = canFull;
            if (GUILayout.Button("Export current", GUILayout.Width(110)))
            {
                ExportCurrentLayer();
            }

            if (GUILayout.Button("Export all layers", GUILayout.Width(118)))
            {
                ExportAllLayers();
            }

            GUI.enabled = visibleBlock == null && _bake != null;
            if (GUILayout.Button("Export visible area", GUILayout.Width(132)))
            {
                ExportVisibleArea();
            }

            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
        }

        void DrawExportSizeControls()
        {
            EditorGUILayout.BeginHorizontal();
            bool wasNative = _exportUseNativeSize;
            _exportUseNativeSize = EditorGUILayout.ToggleLeft("Native", _exportUseNativeSize, GUILayout.Width(58));
            GUI.enabled = !_exportUseNativeSize;
            int presetIdx = IndexOfExportPreset(_exportPresetSize);
            int newIdx = EditorGUILayout.Popup("Size", presetIdx, ExportPresetLabels);
            if (!_exportUseNativeSize)
            {
                _exportPresetSize = LayerExportResampler.PresetSizes[newIdx];
            }

            _exportSquareCanvas = EditorGUILayout.ToggleLeft("Square canvas", _exportSquareCanvas, GUILayout.Width(108));
            _exportResample = (LayerExportResampleMode)EditorGUILayout.EnumPopup(_exportResample, GUILayout.Width(88));
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
            if (wasNative != _exportUseNativeSize)
            {
                Repaint();
            }
        }

        static readonly string[] ExportPresetLabels =
        {
            "64", "128", "256", "512", "1024", "2048", "4096"
        };

        static int IndexOfExportPreset(int value)
        {
            for (int i = 0; i < LayerExportResampler.PresetSizes.Length; i++)
            {
                if (LayerExportResampler.PresetSizes[i] == value)
                {
                    return i;
                }
            }

            return LayerExportResampler.PresetSizes.Length - 1;
        }

        LayerExportSizeSettings GetExportSizeSettings() => new LayerExportSizeSettings
        {
            useNative = _exportUseNativeSize,
            nativePxPerCell = _cropPxPerCell,
            presetSize = _exportPresetSize,
            squareCanvas = _exportSquareCanvas,
            resample = _exportResample
        };

        string GetFullLayerExportBlockReason()
        {
            if (_bake == null)
            {
                return "Назначьте CityBakeAsset.";
            }

            if (TryGetBakeDisplayIssue() != null)
            {
                return TryGetBakeDisplayIssue();
            }

            if (!_exportUseNativeSize)
            {
                return null;
            }

            int pw = _bake.w * _cropPxPerCell;
            int ph = _bake.h * _cropPxPerCell;
            if (!LayerExporter.TryGetNativePixelSize(_bake.w, _bake.h, _cropPxPerCell, out _, out _))
            {
                return LayerExporter.DescribeNativeLimit(pw, ph);
            }

            return null;
        }

        string GetVisibleAreaExportBlockReason()
        {
            if (_bake == null || TryGetBakeDisplayIssue() != null)
            {
                return GetFullLayerExportBlockReason();
            }

            if (!LayerExporter.TryGetVisibleCellRect(
                    _lastMapViewRect, _pan, _zoom, _bake.w, _bake.h, out _, out _, out int cw, out int ch))
            {
                return "Видимая область карты пуста — нажмите Fit или уменьшите zoom.";
            }

            if (!_exportUseNativeSize)
            {
                return null;
            }

            if (!LayerExporter.TryGetNativePixelSize(cw, ch, _cropPxPerCell, out _, out _))
            {
                return LayerExporter.DescribeNativeLimit(cw * _cropPxPerCell, ch * _cropPxPerCell);
            }

            return null;
        }

        string GetCropExportBlockReason(int cellW, int cellH, int pxPerCell)
        {
            if (!LayerExporter.TryGetNativePixelSize(cellW, cellH, pxPerCell, out _, out _))
            {
                return LayerExporter.DescribeNativeLimit(cellW * pxPerCell, cellH * pxPerCell);
            }

            return null;
        }

        void ExportCurrentLayer()
        {
            if (GetFullLayerExportBlockReason() != null)
            {
                return;
            }

            ExportLayerRegionToFile(0, 0, _bake.w, _bake.h, _layer, GetLayerFileName(_layer, 0, 0, _bake.w, _bake.h, false));
        }

        void ExportAllLayers()
        {
            if (GetFullLayerExportBlockReason() != null)
            {
                return;
            }

            if (_bake.access == null || _bake.access.Length != _bake.w * _bake.h)
            {
                _bake.RebuildAccessFromFlags();
            }

            string dir = LayerExporter.GetExportDirectory(_bake);
            var settings = GetExportSizeSettings();
            string sizeTag = LayerExporter.BuildSizeTag(settings);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                EditorUtility.DisplayProgressBar("Export layers", "Подготовка…", 0.02f);
                for (int n = 0; n < AllExportLayers.Length; n++)
                {
                    LayerKind lk = AllExportLayers[n];
                    float prog = (n + 1f) / (AllExportLayers.Length + 1f);
                    EditorUtility.DisplayProgressBar("Export layers", lk.ToString(), prog);
                    if (lk == LayerKind.ComponentsPedestrian)
                    {
                        EnsurePedForExport(prog);
                    }
                    else if (lk == LayerKind.ComponentsZombie)
                    {
                        EnsureZomForExport(prog);
                    }

                    string path = Path.Combine(dir, GetLayerFileName(lk, 0, 0, _bake.w, _bake.h, false));
                    ExportLayerRegionToFile(0, 0, _bake.w, _bake.h, lk, path);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                sw.Stop();
                Debug.Log(FormattableString.Invariant(
                    $"[City] Export all layers ({sizeTag}): {dir}  wall={sw.Elapsed.TotalSeconds:F1}s"));
            }
        }

        void ExportVisibleArea()
        {
            if (GetVisibleAreaExportBlockReason() != null)
            {
                return;
            }

            LayerExporter.TryGetVisibleCellRect(
                _lastMapViewRect, _pan, _zoom, _bake.w, _bake.h, out int i0, out int j0, out int cw, out int ch);
            string path = Path.Combine(
                LayerExporter.GetExportDirectory(_bake),
                GetLayerFileName(_layer, i0, j0, cw, ch, true));
            ExportLayerRegionToFile(i0, j0, cw, ch, _layer, path);
        }

        string GetLayerFileName(LayerKind layer, int i0, int j0, int cw, int ch, bool visibleView)
        {
            string overlaySuffix = LayerViewerComposition.UsesComposer(layer)
                ? LayerExporter.BuildOverlaySuffix(OverlayToggles)
                : string.Empty;
            string sizeTag = LayerExporter.BuildSizeTag(GetExportSizeSettings());
            string stem = LayerExporter.LayerFileStem(layer);
            return visibleView
                ? LayerExporter.BuildVisibleAreaFileName(stem, overlaySuffix, i0, j0, cw, ch, sizeTag)
                : LayerExporter.BuildLayerFileName(stem, overlaySuffix, sizeTag);
        }

        void ExportLayerRegionToFile(
            int i0,
            int j0,
            int cw,
            int ch,
            LayerKind layer,
            string path,
            LayerExportSizeSettings? settingsOverride = null)
        {
            if (_bake.access == null || _bake.access.Length != _bake.w * _bake.h)
            {
                _bake.RebuildAccessFromFlags();
            }

            CityOverlay overlays = LayerViewerComposition.UsesComposer(layer)
                ? LayerViewerComposition.ToCityOverlay(OverlayToggles)
                : CityOverlay.None;
            if (layer == LayerKind.ComponentsPedestrian)
            {
                EnsurePed();
            }
            else if (layer == LayerKind.ComponentsZombie)
            {
                EnsureZom();
            }

            LayerExporter.ExportLayerRegion(
                _bake, layer, overlays, _pedReport, _zomReport, i0, j0, cw, ch,
                settingsOverride ?? GetExportSizeSettings(), path);
        }

        static LayerExportSizeSettings NativeCropSettings(int pxPerCell) => new LayerExportSizeSettings
        {
            useNative = true,
            nativePxPerCell = pxPerCell,
            presetSize = 4096,
            squareCanvas = false,
            resample = LayerExportResampleMode.Nearest
        };

        void EnsureLayerReports()
        {
            if (_layer == LayerKind.ComponentsPedestrian)
            {
                EnsurePed();
            }
            else if (_layer == LayerKind.ComponentsZombie)
            {
                EnsureZom();
            }
        }

        void EnsurePedForExport(float progress)
        {
            if (_pedReport != null)
            {
                return;
            }

            EditorUtility.DisplayProgressBar("Export layers", "ComponentsPedestrian (связность)…", progress);
            _pedReport = AccessConnectivity.Analyze(
                _bake.Grid, _bake.GetAccessArray(), _bake.GetFlagsArray(), _islandMin,
                AccessConnectivity.Mask.Pedestrian);
        }

        void EnsureZomForExport(float progress)
        {
            if (_zomReport != null)
            {
                return;
            }

            EditorUtility.DisplayProgressBar("Export layers", "ComponentsZombie (связность)…", progress);
            _zomReport = AccessConnectivity.Analyze(
                _bake.Grid, _bake.GetAccessArray(), _bake.GetFlagsArray(), _islandMin,
                AccessConnectivity.Mask.Zombie);
        }

        void HandleViewInput(Rect view)
        {
            Event e = Event.current;
            if (!view.Contains(e.mousePosition))
            {
                return;
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F)
            {
                FitToView(view);
                e.Use();
                Repaint();
            }

            if (e.type == EventType.ScrollWheel)
            {
                float old = _zoom;
                _zoom = Mathf.Clamp(_zoom * (e.delta.y > 0 ? 0.9f : 1.1f), MinZoom, MaxZoom);
                Vector2 local = e.mousePosition - view.position;
                _pan = local - (local - _pan) * (_zoom / old);
                e.Use();
                Repaint();
            }

            if (e.type == EventType.MouseDrag && e.button == 0)
            {
                _pan += e.delta;
                e.Use();
                Repaint();
            }

            if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag)
            {
                if (TryMapPixel(view, e.mousePosition, out int i, out int j))
                {
                    _hoverI = i;
                    _hoverJ = j;
                    Vec2d c = _bake.Grid.CellCenter(i, j);
                    _lastCursorX = c.x;
                    _lastCursorZ = c.z;
                    _hasCursorWorld = true;
                }
                else
                {
                    _hoverI = _hoverJ = -1;
                }

                Repaint();
            }
        }

        void DrawMap(Rect view)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            EditorGUI.DrawRect(view, new Color(0.16f, 0.16f, 0.16f, 1f));
            // BeginClip режет карту по контейнеру. Отрицательный GUI.matrix это обходил и карта ехала по всему окну.
            GUI.BeginClip(view);
            Rect img = new Rect(_pan.x, _pan.y, _bake.w * _zoom, _bake.h * _zoom);
            // j=0 (север) лежит внизу Texture2D. UV-flip ставит его к верхней кромке контейнера.
            GUI.DrawTextureWithTexCoords(img, _tex, new Rect(0f, 1f, 1f, -1f));
            GUI.EndClip();
        }

        void DrawTooltip(Rect view)
        {
            if (_hoverI < 0 || _bake == null)
            {
                return;
            }

            int i = _hoverI, j = _hoverJ;
            CellFlags flags = _bake.GetFlags(i, j);
            ushort uf = (ushort)flags;
            CityAccess access = _bake.GetAccess(i, j);
            ushort bid = _bake.GetBuildingId(i, j);
            Vec2d c = _bake.Grid.CellCenter(i, j);
            long osm = 0;
            if (bid > 0 && _bake.buildings != null)
            {
                for (int b = 0; b < _bake.buildings.Length; b++)
                {
                    if (_bake.buildings[b].id == bid)
                    {
                        osm = _bake.buildings[b].osmId;
                        break;
                    }
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine($"cell ({i},{j})  world ({c.x:F2},{c.z:F2})");
            sb.AppendLine($"access={access}");
            sb.AppendLine($"flags={FormatFlags(flags)}");
            sb.AppendLine(FormatOverlayTooltip(uf, OverlayToggles));
            sb.Append($"buildingId={bid}");
            if (osm != 0)
            {
                sb.Append($"  osmId={osm}");
            }

            GUI.Label(new Rect(view.x + 8, view.yMax - 88, view.width - 16, 84), sb.ToString(), EditorStyles.helpBox);
        }

        static string FormatOverlayTooltip(ushort f, OverlayEnable ov)
        {
            List<string> names = GetMatchingOverlayNames(f, ov);
            if (names.Count == 0)
            {
                return "overlay: —";
            }

            return "overlay: " + string.Join(", ", names);
        }

        bool TryMapPixel(Rect view, Vector2 mouse, out int i, out int j)
        {
            i = j = -1;
            Vector2 local = mouse - view.position - _pan;
            float fx = local.x / _zoom;
            float fy = (_bake.h * _zoom - local.y) / _zoom;
            i = Mathf.FloorToInt(fx);
            j = Mathf.FloorToInt(fy);
            return _bake.Grid.InBounds(i, j);
        }

        void SaveBakePathPrefs()
        {
            if (_bake == null)
            {
                return;
            }

            string path = AssetDatabase.GetAssetPath(_bake);
            if (!string.IsNullOrEmpty(path))
            {
                EditorPrefs.SetString(PrefsKeyBake, path);
            }
        }

        void RequestFit()
        {
            _pendingFit = true;
        }

        static bool IsMapDistrictBake(CityBakeAsset bake)
        {
            return bake != null && bake.name == "CityBake_map";
        }

        static string GetModelAssetPathForBake(CityBakeAsset bake)
        {
            if (bake == null)
            {
                return null;
            }

            string bakePath = AssetDatabase.GetAssetPath(bake);
            if (string.IsNullOrEmpty(bakePath))
            {
                return null;
            }

            string fileName = Path.GetFileNameWithoutExtension(bakePath);
            if (!fileName.StartsWith(BakeNamePrefix, StringComparison.Ordinal))
            {
                return null;
            }

            string suffix = fileName.Substring(BakeNamePrefix.Length);
            string dir = Path.GetDirectoryName(bakePath)!.Replace('\\', '/');
            return $"{dir}/{ModelNamePrefix}{suffix}.asset";
        }

        void TryAssignModelFromBake()
        {
            if (_bake == null)
            {
                _cityModel = null;
                return;
            }

            string modelPath = GetModelAssetPathForBake(_bake);
            if (string.IsNullOrEmpty(modelPath))
            {
                _cityModel = null;
                return;
            }

            _cityModel = AssetDatabase.LoadAssetAtPath<CityModelAsset>(modelPath);
        }

        void FitToView(Rect view)
        {
            if (_bake == null || _tex == null || view.width < 1f || view.height < 1f)
            {
                return;
            }

            float zw = view.width / _bake.w;
            float zh = view.height / _bake.h;
            _zoom = Mathf.Clamp(Mathf.Min(zw, zh), MinZoom, MaxZoom);
            float mw = _bake.w * _zoom;
            float mh = _bake.h * _zoom;
            _pan = new Vector2((view.width - mw) * 0.5f, (view.height - mh) * 0.5f);
        }

        string TryGetBakeDisplayIssue()
        {
            if (_bake == null)
            {
                return "Назначьте CityBakeAsset (Bake Grid).";
            }

            if (_bake.w <= 0 || _bake.h <= 0)
            {
                return $"Bake «{_bake.name}»: сетка {_bake.w}×{_bake.h} — нет данных для отображения.";
            }

            if (_bake.flagsBytes == null || _bake.flagsBytes.Length == 0)
            {
                return $"Bake «{_bake.name}» ({_bake.w}×{_bake.h}): пустой flagsBytes — перебейк или проверьте ассет.";
            }

            int expected = _bake.w * _bake.h * 2;
            if (_bake.flagsBytes.Length < expected)
            {
                return
                    $"Bake «{_bake.name}» ({_bake.w}×{_bake.h}): flagsBytes {_bake.flagsBytes.Length} байт, ожидалось ≥ {expected}.";
            }

            int maxSide = Mathf.Max(_bake.w, _bake.h);
            if (maxSide > MaxPreviewTexSide)
            {
                return
                    $"Bake «{_bake.name}» ({_bake.w}×{_bake.h}): превью 1 px/клетка, сторона {maxSide} > {MaxPreviewTexSide}. Уменьшите район или используйте bake поменьше.";
            }

            return null;
        }

        void RebuildTexture()
        {
            DestroyTex();
            if (_bake == null || TryGetBakeDisplayIssue() != null)
            {
                return;
            }

            int w = _bake.w, h = _bake.h;
            _tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color32[w * h];
            if (_layer == LayerKind.ComponentsPedestrian)
            {
                EnsurePed();
            }
            else if (_layer == LayerKind.ComponentsZombie)
            {
                EnsureZom();
            }

            CityOverlay overlays = LayerViewerComposition.UsesComposer(_layer)
                ? LayerViewerComposition.ToCityOverlay(OverlayToggles)
                : CityOverlay.None;
            LayerViewerComposition.FillLayerPixels(_bake, _layer, overlays, _pedReport, _zomReport, pixels);

            _tex.SetPixels32(pixels);
            _tex.Apply(false, false);
        }

        static List<string> GetMatchingOverlayNames(ushort f, OverlayEnable ov)
        {
            var list = new List<string>(6);
            if (ov.roadRail && MatchesRoadRail(f))
            {
                list.Add("Road|Rail");
            }

            if (ov.unmarked && MatchesUnmarked(f))
            {
                list.Add("Unmarked");
            }

            if (ov.crosswalk && MatchesCrosswalk(f))
            {
                list.Add("Crosswalk");
            }

            if (ov.gatePassage && MatchesGatePassage(f))
            {
                list.Add("Gate|Passage");
            }

            if (ov.tram && MatchesTram(f))
            {
                list.Add("Tram");
            }

            if (ov.bridge && MatchesBridge(f))
            {
                list.Add("Bridge");
            }

            return list;
        }

        static bool MatchesRoadRail(ushort f) =>
            (f & (ushort)CellFlags.Road) != 0 && (f & (ushort)CellFlags.Rail) != 0;

        static bool MatchesUnmarked(ushort f)
        {
            if ((f & (ushort)CellFlags.Road) == 0 || (f & (ushort)CellFlags.Crosswalk) != 0)
            {
                return false;
            }

            ushort sw = (ushort)(CellFlags.Sidewalk | CellFlags.SidewalkGenerated);
            return (f & sw) != 0;
        }

        static bool MatchesCrosswalk(ushort f) => (f & (ushort)CellFlags.Crosswalk) != 0;

        static bool MatchesGatePassage(ushort f) =>
            (f & (ushort)(CellFlags.Gate | CellFlags.BuildingPassage)) != 0;

        static bool MatchesBridge(ushort f) => (f & (ushort)CellFlags.Bridge) != 0;

        static bool MatchesTram(ushort f) => (f & (ushort)CellFlags.Tram) != 0;

        string TryGetParametricCropBlockReason()
        {
            if (_bake == null || TryGetBakeDisplayIssue() != null)
            {
                return null;
            }

            if (!TryGetCropCells(_cropCenterX, _cropCenterZ, _cropSizeM, out _, out _, out int cw, out int ch, out int px))
            {
                return null;
            }

            return GetCropExportBlockReason(cw, ch, px);
        }

        bool TryGetCropCells(
            double centerX,
            double centerZ,
            float sizeM,
            out int i0,
            out int j0,
            out int cw,
            out int ch,
            out int pxPerCell)
        {
            i0 = j0 = cw = ch = 0;
            pxPerCell = _cropPxPerCell;
            if (_bake == null)
            {
                return false;
            }

            float cell = _bake.cell;
            int cells = Math.Max(1, (int)Math.Round(sizeM / cell));
            double half = sizeM * 0.5;
            var origin = new Vec2d(centerX - half, centerZ - half);
            _bake.Grid.WorldToCell(origin, out i0, out j0);
            i0 = Mathf.Clamp(i0, 0, Math.Max(0, _bake.w - cells));
            j0 = Mathf.Clamp(j0, 0, Math.Max(0, _bake.h - cells));
            cw = Math.Min(cells, _bake.w - i0);
            ch = Math.Min(cells, _bake.h - j0);
            pxPerCell = Math.Max(pxPerCell, (400 + cw - 1) / Math.Max(1, cw));
            return cw > 0 && ch > 0;
        }

        void ExportParametricCrop()
        {
            if (_bake == null || TryGetParametricCropBlockReason() != null)
            {
                return;
            }

            int ix = (int)Math.Round(_cropCenterX);
            int iz = (int)Math.Round(_cropCenterZ);
            int isize = Math.Max(1, (int)Math.Round(_cropSizeM));
            TryGetCropCells(_cropCenterX, _cropCenterZ, _cropSizeM, out _, out _, out _, out _, out int px);
            string name = FormattableString.Invariant($"crop_x{ix}_z{iz}_{isize}m_{px}px.png");
            string path = Path.Combine(LayerExporter.GetExportDirectory(_bake), name);
            WriteCropPng(path, _cropCenterX, _cropCenterZ, _cropSizeM, _cropPxPerCell, toReportsDir: false);
        }

        void ExportNamedCrop(string fileName, double centerX, double centerZ, bool toReportsDir = false)
        {
            string dir = toReportsDir ? ProjectReportsDir() : LayerExporter.GetExportDirectory(_bake);
            string path = Path.Combine(dir, fileName);
            WriteCropPng(path, centerX, centerZ, _cropSizeM, _cropPxPerCell, toReportsDir);
        }

        void WriteCropPng(
            string path,
            double centerX,
            double centerZ,
            float sizeM,
            int pxPerCell,
            bool toReportsDir)
        {
            if (_bake == null)
            {
                return;
            }

            if (!TryGetCropCells(centerX, centerZ, sizeM, out int i0, out int j0, out int cw, out int ch, out pxPerCell))
            {
                return;
            }

            string block = GetCropExportBlockReason(cw, ch, pxPerCell);
            if (block != null)
            {
                Debug.LogWarning("[City] " + block);
                return;
            }

            ExportLayerRegionToFile(i0, j0, cw, ch, _layer, path, NativeCropSettings(pxPerCell));
            Debug.Log(toReportsDir
                ? "[City] Preset crop " + path
                : "[City] Exported crop " + path);
        }

        bool TryGetPankeCenter(out double x, out double z)
        {
            x = z = 0;
            if (!HasModel)
            {
                return false;
            }

            Waterway[] wws = _cityModel.model.waterways;
            if (wws == null)
            {
                return false;
            }

            for (int i = 0; i < wws.Length; i++)
            {
                Waterway w = wws[i];
                if (w == null || w.osmId != PankeWaterwayOsmId || w.points == null || w.points.Length == 0)
                {
                    continue;
                }

                double sx = 0, sz = 0;
                for (int p = 0; p < w.points.Length; p++)
                {
                    sx += w.points[p].x;
                    sz += w.points[p].z;
                }

                x = sx / w.points.Length;
                z = sz / w.points.Length;
                return true;
            }

            return false;
        }

        static void BuildingCenterWorld(CityBakeAsset bake, long osmId, out double x, out double z)
        {
            var ij = BuildingCenterCell(bake, osmId);
            Vec2d c = bake.Grid.CellCenter(ij.i, ij.j);
            x = c.x;
            z = c.z;
        }

        static (int i, int j) BuildingCenterCell(CityBakeAsset bake, long osmId)
        {
            if (bake.buildings != null)
            {
                for (int b = 0; b < bake.buildings.Length; b++)
                {
                    if (bake.buildings[b].osmId == osmId)
                    {
                        var info = bake.buildings[b];
                        return ((info.minI + info.maxI) / 2, (info.minJ + info.maxJ) / 2);
                    }
                }
            }

            return (bake.w / 2, bake.h / 2);
        }

        static string ProjectReportsDir()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", ReportsImgDir));
        }

        void EnsurePed()
        {
            if (_pedReport != null)
            {
                return;
            }

            _pedReport = AccessConnectivity.Analyze(
                _bake.Grid, _bake.GetAccessArray(), _bake.GetFlagsArray(), _islandMin,
                AccessConnectivity.Mask.Pedestrian);
        }

        void EnsureZom()
        {
            if (_zomReport != null)
            {
                return;
            }

            _zomReport = AccessConnectivity.Analyze(
                _bake.Grid, _bake.GetAccessArray(), _bake.GetFlagsArray(), _islandMin,
                AccessConnectivity.Mask.Zombie);
        }

        void DestroyTex()
        {
            if (_tex != null)
            {
                DestroyImmediate(_tex);
                _tex = null;
            }
        }

        static string FormatFlags(CellFlags f)
        {
            if (f == CellFlags.None)
            {
                return "None";
            }

            var sb = new StringBuilder();
            foreach (CellFlags bit in Enum.GetValues(typeof(CellFlags)))
            {
                if (bit == CellFlags.None)
                {
                    continue;
                }

                if ((f & bit) != 0)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append('|');
                    }

                    sb.Append(bit);
                }
            }

            return sb.ToString();
        }

        /// <summary>Batch export for REPORT-003 (без оверлеев).</summary>
        public static void ExportReportImages(CityBakeAsset bake, string outDir, int scale = 1)
        {
            if (bake == null)
            {
                throw new ArgumentNullException(nameof(bake));
            }

            Directory.CreateDirectory(outDir);
            if (bake.access == null || bake.access.Length != bake.w * bake.h)
            {
                bake.RebuildAccessFromFlags();
            }

            int islandMin = 200;
            var ped = AccessConnectivity.Analyze(bake.Grid, bake.GetAccessArray(), bake.GetFlagsArray(), islandMin, AccessConnectivity.Mask.Pedestrian);
            var zom = AccessConnectivity.Analyze(bake.Grid, bake.GetAccessArray(), bake.GetFlagsArray(), islandMin, AccessConnectivity.Mask.Zombie);

            WriteScaledLayer(bake, Path.Combine(outDir, "access.png"), scale, LayerKind.Access, CityOverlay.None, null, null);
            WriteScaledLayer(bake, Path.Combine(outDir, "components_pedestrian.png"), scale, LayerKind.ComponentsPedestrian,
                CityOverlay.None, ped, null);
            WriteScaledLayer(bake, Path.Combine(outDir, "components_zombie.png"), scale, LayerKind.ComponentsZombie,
                CityOverlay.None, null, zom);

            const int cropCells = 100;
            const int px = 4;
            WriteLegacyCrop(bake, Path.Combine(outDir, "crop_panke_osloer.png"), WorldToCell(bake, 68.59, 54.17), cropCells, px);
            WriteLegacyCrop(bake, Path.Combine(outDir, "crop_prinzenallee_88_49.png"), WorldToCell(bake, 88, 49), cropCells, px);
            WriteLegacyCrop(bake, Path.Combine(outDir, "crop_courtyard_3583425.png"),
                BuildingCenterCell(bake, CourtyardBuildingOsmId), cropCells, px);
        }

        static (int i, int j) WorldToCell(CityBakeAsset bake, double x, double z)
        {
            bake.Grid.WorldToCell(new Vec2d(x, z), out int i, out int j);
            return (i, j);
        }

        static void WriteScaledLayer(
            CityBakeAsset bake,
            string path,
            int scale,
            LayerKind layer,
            CityOverlay overlays,
            AccessConnectivity.Report pedReport,
            AccessConnectivity.Report zomReport)
        {
            int w = bake.w, h = bake.h;
            var pixels = new Color32[w * h];
            LayerViewerComposition.FillLayerPixels(bake, layer, overlays, pedReport, zomReport, pixels);
            var tex = new Texture2D(w * scale, h * scale, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                Color32 c = pixels[i + j * w];
                for (int dy = 0; dy < scale; dy++)
                for (int dx = 0; dx < scale; dx++)
                {
                    tex.SetPixel(i * scale + dx, j * scale + dy, c);
                }
            }

            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            DestroyImmediate(tex);
        }

        static void WriteLegacyCrop(CityBakeAsset bake, string path, (int i, int j) center, int cells, int pxPerCell)
        {
            int half = cells / 2;
            int i0 = Mathf.Clamp(center.i - half, 0, bake.w - cells);
            int j0 = Mathf.Clamp(center.j - half, 0, bake.h - cells);
            int cw = Math.Min(cells, bake.w - i0);
            int ch = Math.Min(cells, bake.h - j0);
            pxPerCell = Math.Max(pxPerCell, (400 + cw - 1) / Math.Max(1, cw));
            var layerPixels = new Color32[bake.w * bake.h];
            LayerViewerComposition.FillLayerPixels(bake, LayerKind.Access, CityOverlay.None, null, null, layerPixels);
            var tex = new Texture2D(cw * pxPerCell, ch * pxPerCell, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point
            };

            for (int j = 0; j < ch; j++)
            for (int i = 0; i < cw; i++)
            {
                Color32 c = layerPixels[(i0 + i) + (j0 + j) * bake.w];
                for (int dy = 0; dy < pxPerCell; dy++)
                for (int dx = 0; dx < pxPerCell; dx++)
                {
                    tex.SetPixel(i * pxPerCell + dx, j * pxPerCell + dy, c);
                }
            }

            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            DestroyImmediate(tex);
        }

        /// <summary>Четыре пресета 5B в DOC/reports/img (оверлеи по умолчанию: Crosswalk).</summary>
        public static string ExportTaskPresets(CityBakeAsset bake, CityModelAsset model, long crossingOsmId = 0)
        {
            s_batchExportDepth++;
            LayersViewerWindow window = null;
            try
            {
                window = CreateInstance<LayersViewerWindow>();
                window._bake = bake;
                window._cityModel = model;
                window._layer = LayerKind.Access;
                window._ovCrosswalk = true;
                window._ovUnmarked = false;
                window._ovRoadRail = false;
                window._ovBridge = false;
                window._ovGatePassage = false;
                window._ovTram = true;
                window._cropSizeM = 50f;
                window._cropPxPerCell = 4;
                window.ReloadCrossings();

                var sb = new StringBuilder();
                if (window.HasModel && window.TryGetPankeCenter(out double px, out double pz))
                {
                    window.ExportNamedCrop("crop_panke_osloer.png", px, pz, toReportsDir: true);
                    sb.AppendLine("crop_panke_osloer.png");
                }

                window.ExportNamedCrop("crop_prinzenallee_88_49.png", 88, 49, toReportsDir: true);
                sb.AppendLine("crop_prinzenallee_88_49.png");
                BuildingCenterWorld(bake, CourtyardBuildingOsmId, out double bx, out double bz);
                window.ExportNamedCrop("crop_courtyard_3583425.png", bx, bz, toReportsDir: true);
                sb.AppendLine("crop_courtyard_3583425.png");

                if (window._crossings.Length > 0)
                {
                    CrossingEntry pick = window._crossings[0];
                    if (crossingOsmId != 0)
                    {
                        for (int i = 0; i < window._crossings.Length; i++)
                        {
                            if (window._crossings[i].osmId == crossingOsmId)
                            {
                                pick = window._crossings[i];
                                break;
                            }
                        }
                    }

                    string fn = FormattableString.Invariant($"crop_crossing_{pick.osmId}.png");
                    window.ExportNamedCrop(fn, pick.midX, pick.midZ, toReportsDir: true);
                    sb.AppendLine(fn);
                }

                return sb.ToString();
            }
            finally
            {
                s_batchExportDepth--;
                if (window != null)
                {
                    DestroyImmediate(window);
                }
            }
        }
    }
}