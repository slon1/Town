using UnityEngine;
using ZombieCity.City;
using ZombieCity.City.Core;

namespace ZombieCity.City.EditorTools
{
    /// <summary>ADR-005 §4 — единая раскраска через Core <see cref="LayerComposer"/>.</summary>
    public static class LayerViewerComposition
    {
        static readonly Color32 ComponentsEmpty = Hex("#202020");

        public static CityLayer ToCityLayer(LayersViewerWindow.LayerKind kind) => kind switch
        {
            LayersViewerWindow.LayerKind.Access => CityLayer.Access,
            LayersViewerWindow.LayerKind.Flags => CityLayer.Flags,
            LayersViewerWindow.LayerKind.BuildingId => CityLayer.BuildingId,
            _ => CityLayer.Access
        };

        public static bool UsesComposer(LayersViewerWindow.LayerKind kind) =>
            kind is LayersViewerWindow.LayerKind.Access
                or LayersViewerWindow.LayerKind.Flags
                or LayersViewerWindow.LayerKind.BuildingId;

        public static CityOverlay ToCityOverlay(LayersViewerWindow.OverlayEnable ov)
        {
            CityOverlay o = CityOverlay.None;
            if (ov.roadRail)
            {
                o |= CityOverlay.RailOnRoad;
            }

            if (ov.unmarked)
            {
                o |= CityOverlay.UnmarkedCrossing;
            }

            if (ov.crosswalk)
            {
                o |= CityOverlay.Crosswalk;
            }

            if (ov.gatePassage)
            {
                o |= CityOverlay.GatePassage;
            }

            if (ov.tram)
            {
                o |= CityOverlay.Tram;
            }

            if (ov.bridge)
            {
                o |= CityOverlay.Bridge;
            }

            return o;
        }

        public static void FillLayerPixels(
            CityBakeAsset bake,
            LayersViewerWindow.LayerKind kind,
            CityOverlay overlays,
            AccessConnectivity.Report pedReport,
            AccessConnectivity.Report zomReport,
            Color32[] pixels)
        {
            int w = bake.w;
            int h = bake.h;
            int count = w * h;
            if (UsesComposer(kind))
            {
                var rgba = new uint[count];
                LayerComposer.Compose(
                    w,
                    h,
                    bake.GetFlagsArray(),
                    bake.GetBuildingIdArray(),
                    bake.GetAccessArray(),
                    ToCityLayer(kind),
                    overlays,
                    rgba);
                for (int i = 0; i < count; i++)
                {
                    pixels[i] = UintToColor32(rgba[i]);
                }

                return;
            }

            int[] componentIds = kind == LayersViewerWindow.LayerKind.ComponentsPedestrian
                ? pedReport?.cellComponentId
                : zomReport?.cellComponentId;
            if (componentIds == null || componentIds.Length != count)
            {
                for (int i = 0; i < count; i++)
                {
                    pixels[i] = ComponentsEmpty;
                }

                return;
            }

            for (int i = 0; i < count; i++)
            {
                int cid = componentIds[i];
                pixels[i] = cid == 0 ? ComponentsEmpty : HashComponentColor((ushort)(cid * 17));
            }
        }

        public static Color32 SamplePixel(
            CityBakeAsset bake,
            LayersViewerWindow.LayerKind kind,
            CityOverlay overlays,
            AccessConnectivity.Report pedReport,
            AccessConnectivity.Report zomReport,
            int i,
            int j)
        {
            int idx = i + j * bake.w;
            if (UsesComposer(kind))
            {
                var rgba = new uint[1];
                LayerComposer.Compose(
                    1,
                    1,
                    new[] { bake.GetFlagsArray()[idx] },
                    new[] { bake.GetBuildingIdArray()[idx] },
                    new[] { bake.GetAccessArray()[idx] },
                    ToCityLayer(kind),
                    overlays,
                    rgba);
                return UintToColor32(rgba[0]);
            }

            int[] componentIds = kind == LayersViewerWindow.LayerKind.ComponentsPedestrian
                ? pedReport?.cellComponentId
                : zomReport?.cellComponentId;
            if (componentIds == null || idx >= componentIds.Length)
            {
                return ComponentsEmpty;
            }

            int cid = componentIds[idx];
            return cid == 0 ? ComponentsEmpty : HashComponentColor((ushort)(cid * 17));
        }

        public static Color32 UintToColor32(uint p) =>
            new Color32((byte)p, (byte)(p >> 8), (byte)(p >> 16), (byte)(p >> 24));

        public static Color32 HashComponentColor(ushort id)
        {
            unchecked
            {
                uint x = id * 2654435761u;
                return new Color32(
                    (byte)(40 + (x & 0x7F)),
                    (byte)(40 + ((x >> 8) & 0x7F)),
                    (byte)(40 + ((x >> 16) & 0x7F)),
                    255);
            }
        }

        static Color32 Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out Color c);
            return c;
        }
    }
}