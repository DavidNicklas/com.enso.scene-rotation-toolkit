using UnityEditor;
using UnityEngine;

namespace SceneRotationToolkit.Editor
{
    public static class SceneViewCameraUtility
    {
        private const string ORIENTATION_OVERLAY_ID = "Orientation";

        // Roughly the duration of SceneView.LookAt's animation. A new rotation requested within this window
        // is based on the last target instead of the half-animated camera, so fast key presses don't drift.
        private const double ROTATION_ANIMATION_TIME = 0.5;

        // Settings the user had before the tool changed them, persisted so they survive domain reloads and restarts
        private static class Keys
        {
            public const string UNITY_2D_MODE      = "SceneRotationToolkit.Restore.Unity2DMode";
            public const string ORTHOGRAPHIC       = "SceneRotationToolkit.Restore.Orthographic";
            public const string ROTATION_LOCKED    = "SceneRotationToolkit.Restore.RotationLocked";
            public const string ORIENTATION_GIZMO  = "SceneRotationToolkit.Restore.OrientationGizmo";
        }

        private static SceneView pendingView;
        private static Quaternion pendingRotation;
        private static double pendingUntil;

        /// <summary>
        /// The "up" direction of the currently edited world, i.e. world up rotated around Z by the scene rotation
        /// </summary>
        public static Vector3 GetSceneUp(float sceneZRotation)
        {
            return Quaternion.AngleAxis(sceneZRotation, Vector3.forward) * Vector3.up;
        }

        /// <summary>
        /// True if the Scene View was in Unity's own 2D mode when the tool got enabled
        /// </summary>
        public static bool WasInUnity2DMode => EditorPrefs.GetBool(Keys.UNITY_2D_MODE, false);

        /// <summary>
        /// Call whenever the camera rotation is changed directly (orbit, fly), so a pending rotation target is discarded
        /// </summary>
        public static void ClearPendingRotation()
        {
            pendingView = null;
        }

        /// <summary>
        /// Applies the change between two tool states to the scene view camera.
        /// The current view direction is kept relative to the edited world, and every Scene View setting
        /// the tool overrides is restored when the tool (or fake 2D mode) is turned off again.
        /// </summary>
        public static void ApplyTransition(SceneView sv, SceneViewStateSnapshot from, SceneViewStateSnapshot to, string notificationMessage = "")
        {
            if (sv == null) return;

            bool enabling  = !from.enableTool && to.enableTool;
            bool disabling = from.enableTool && !to.enableTool;
            bool entering2D = !from.is2DMode && to.is2DMode;
            bool leaving2D  = from.is2DMode && !to.is2DMode;

            // Unity's own 2D mode locks the camera to world up, so it has to be off while the tool is active
            if (enabling)
            {
                EditorPrefs.SetBool(Keys.UNITY_2D_MODE, sv.in2DMode);
                sv.in2DMode = false;
            }

            if (leaving2D) RestoreFake2DSettings(sv);
            if (entering2D) EnterFake2DSettings(sv);

            Quaternion target;
            if (to.is2DMode)
            {
                // Fake 2D: look straight at the world, with the world's up pointing up on screen
                target = Quaternion.LookRotation(Vector3.forward, GetSceneUp(to.sceneZRotation));
            }
            else
            {
                // 3D: rotate the current view by the change in scene rotation, so the camera keeps
                // the same angle to the newly edited world as it had to the previous one
                float delta = Mathf.DeltaAngle(from.sceneZRotation, to.sceneZRotation);
                target = Quaternion.AngleAxis(delta, Vector3.forward) * GetBaseRotation(sv);
            }

            sv.LookAt(sv.pivot, target, sv.size, sv.orthographic, false);

            pendingView = sv;
            pendingRotation = target;
            pendingUntil = EditorApplication.timeSinceStartup + ROTATION_ANIMATION_TIME;

            if (disabling && WasInUnity2DMode)
            {
                ClearPendingRotation();
                sv.in2DMode = true;
            }

            if (!string.IsNullOrEmpty(notificationMessage))
            {
                sv.ShowNotification(new GUIContent(notificationMessage), 1.5f);
            }
            sv.Repaint();
        }

        private static Quaternion GetBaseRotation(SceneView sv)
        {
            if (pendingView == sv && EditorApplication.timeSinceStartup < pendingUntil)
                return pendingRotation;

            return sv.rotation;
        }

        private static void EnterFake2DSettings(SceneView sv)
        {
            EditorPrefs.SetBool(Keys.ORTHOGRAPHIC, sv.orthographic);
            EditorPrefs.SetBool(Keys.ROTATION_LOCKED, sv.isRotationLocked);
            EditorPrefs.SetBool(Keys.ORIENTATION_GIZMO, GetOrientationGizmoDisplayed(sv));

            sv.orthographic = true;
            sv.isRotationLocked = true;
            SetOrientationGizmoDisplayed(sv, false);
        }

        private static void RestoreFake2DSettings(SceneView sv)
        {
            sv.orthographic = EditorPrefs.GetBool(Keys.ORTHOGRAPHIC, false);
            sv.isRotationLocked = EditorPrefs.GetBool(Keys.ROTATION_LOCKED, false);
            SetOrientationGizmoDisplayed(sv, EditorPrefs.GetBool(Keys.ORIENTATION_GIZMO, true));
        }

        private static bool GetOrientationGizmoDisplayed(SceneView sv)
        {
            return !sv.TryGetOverlay(ORIENTATION_OVERLAY_ID, out var overlay) || overlay.displayed;
        }

        private static void SetOrientationGizmoDisplayed(SceneView sv, bool displayed)
        {
            if (sv.TryGetOverlay(ORIENTATION_OVERLAY_ID, out var overlay))
                overlay.displayed = displayed;
        }
    }
}
