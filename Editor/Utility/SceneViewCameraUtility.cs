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
            public const string VIEW_BEFORE_2D     = "SceneRotationToolkit.Restore.ViewBefore2D";
        }

        /// <summary>
        /// The 3D camera view right before entering fake 2D mode
        /// </summary>
        [System.Serializable]
        private struct SavedView
        {
            public Vector3 pivot;
            public Quaternion rotation;
            public float size;
            public float sceneZRotation;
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

            // The projection is not set directly (that snaps), it is handed to LookAt below,
            // which blends perspective <-> orthographic together with the rotation, like Unity's own 2D toggle
            bool targetOrthographic = sv.orthographic;
            Vector3 targetPivot = sv.pivot;
            float targetSize = sv.size;

            // Rotation the 3D view is based on. Normally the current camera, after leaving 2D the saved view
            Quaternion baseRotation = GetBaseRotation(sv);
            float baseSceneZ = from.sceneZRotation;

            if (leaving2D)
            {
                // Unlock before LookAt so nothing holds the rotation in place
                targetOrthographic = RestoreFake2DSettings(sv);

                // Go back to where the camera was before entering 2D
                if (TryTakeSavedView(out var saved))
                {
                    targetPivot = saved.pivot;
                    targetSize = saved.size;
                    baseRotation = saved.rotation;
                    baseSceneZ = saved.sceneZRotation;
                }
            }

            if (entering2D)
            {
                SaveFake2DSettings(sv);
                SaveView(sv.pivot, baseRotation, sv.size, from.sceneZRotation);
                targetOrthographic = true;
            }

            // In fake 2D the camera looks straight along Z, so the pivot depth is invisible. Keeping it on Z = 0
            // makes objects created at the pivot (GameObject > Create ...) land on the 2D plane
            if (to.is2DMode) targetPivot.z = 0f;

            Quaternion target;
            if (to.is2DMode)
            {
                // Fake 2D: look straight at the world, with the world's up pointing up on screen
                target = Quaternion.LookRotation(Vector3.forward, GetSceneUp(to.sceneZRotation));
            }
            else
            {
                // 3D: rotate the view by the change in scene rotation, so the camera keeps
                // the same angle to the newly edited world as it had to the previous one
                // (if the world was switched while in 2D, the saved view is turned to the new world)
                float delta = Mathf.DeltaAngle(baseSceneZ, to.sceneZRotation);
                target = Quaternion.AngleAxis(delta, Vector3.forward) * baseRotation;
            }

            sv.LookAt(targetPivot, target, targetSize, targetOrthographic, false);

            pendingView = sv;
            pendingRotation = target;
            pendingUntil = EditorApplication.timeSinceStartup + ROTATION_ANIMATION_TIME;

            // Lock only after the animated transition was started, so the lock cannot block it
            if (entering2D) LockFake2DSettings(sv);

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

        private static void SaveView(Vector3 pivot, Quaternion rotation, float size, float sceneZRotation)
        {
            var view = new SavedView
            {
                pivot = pivot,
                rotation = rotation,
                size = size,
                sceneZRotation = sceneZRotation
            };
            EditorPrefs.SetString(Keys.VIEW_BEFORE_2D, JsonUtility.ToJson(view));
        }

        /// <summary>
        /// Reads and clears the view saved when entering 2D. False if there is none (e.g. 2D was entered by an older version)
        /// </summary>
        private static bool TryTakeSavedView(out SavedView view)
        {
            view = default;

            string json = EditorPrefs.GetString(Keys.VIEW_BEFORE_2D, string.Empty);
            EditorPrefs.DeleteKey(Keys.VIEW_BEFORE_2D);
            if (string.IsNullOrEmpty(json)) return false;

            view = JsonUtility.FromJson<SavedView>(json);
            return view.size > 0f;
        }

        private static void SaveFake2DSettings(SceneView sv)
        {
            EditorPrefs.SetBool(Keys.ORTHOGRAPHIC, sv.orthographic);
            EditorPrefs.SetBool(Keys.ROTATION_LOCKED, sv.isRotationLocked);
            EditorPrefs.SetBool(Keys.ORIENTATION_GIZMO, GetOrientationGizmoDisplayed(sv));
        }

        private static void LockFake2DSettings(SceneView sv)
        {
            sv.isRotationLocked = true;
            SetOrientationGizmoDisplayed(sv, false);
        }

        /// <summary>
        /// Restores rotation lock and orientation gizmo, and returns the projection to blend back to
        /// </summary>
        private static bool RestoreFake2DSettings(SceneView sv)
        {
            sv.isRotationLocked = EditorPrefs.GetBool(Keys.ROTATION_LOCKED, false);
            SetOrientationGizmoDisplayed(sv, EditorPrefs.GetBool(Keys.ORIENTATION_GIZMO, true));
            return EditorPrefs.GetBool(Keys.ORTHOGRAPHIC, false);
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
