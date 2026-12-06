using UnityEditor;
using UnityEngine;

namespace SceneRotationToolkit.Editor
{
    public static class SRT_3DModeController
    {
        // Hints keep the control IDs stable even if other controls are added or removed in the Scene View
        private static readonly int OrbitControlHint = "SceneRotationToolkit.Orbit".GetHashCode();
        private static readonly int FPSControlHint = "SceneRotationToolkit.FPS".GetHashCode();

        private static readonly SRT_OrbitController OrbitController = new();
        private static readonly SRT_FPSController FPSController = new();

        public static void Handle(SceneView sv, Event e)
        {
            if (sv == null) return;

            // IMGUI control IDs must be requested on every event, in the same order
            int orbitControlId = GUIUtility.GetControlID(OrbitControlHint, FocusType.Passive);
            int fpsControlId = GUIUtility.GetControlID(FPSControlHint, FocusType.Passive);

            if (sv.in2DMode) return;

            // Alt + RMB zoom is left to Unity
            if (!FPSController.IsActive && !OrbitController.IsActive && IsZoomRelevant(e)) return;

            if (!OrbitController.IsActive && FPSController.IsRelevant(e))
            {
                if (FPSController.Handle(sv, e, fpsControlId))
                    return;
            }

            if (!FPSController.IsActive && OrbitController.IsRelevant(e))
            {
                OrbitController.Handle(sv, e, orbitControlId);
            }
        }

        private static bool IsZoomRelevant(Event e)
        {
            return e.alt && e.type == EventType.MouseDown && e.button == 1;
        }
    }
}
