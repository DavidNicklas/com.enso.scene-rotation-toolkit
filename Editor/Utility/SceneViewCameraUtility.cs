using System.Reflection;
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

        // The 3D view Unity remembered for its own 2D mode, captured when the toolkit takes over from Unity's 2D
        private static bool hasUnity3DView;
        private static Quaternion unity3DRotation;
        private static bool unity3DOrthographic;
        private static float unity3DSceneZ;

        private static readonly FieldInfo LastSceneViewOrthoField =
            typeof(SceneView).GetField("m_LastSceneViewOrtho", BindingFlags.Instance | BindingFlags.NonPublic);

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

            if (enabling) EditorPrefs.SetBool(Keys.UNITY_2D_MODE, sv.in2DMode);

            // A captured Unity 3D view only belongs to the next entry into fake 2D
            if (disabling || leaving2D) hasUnity3DView = false;

            // Unity's own 2D mode locks the camera to world up, so it has to be off while the tool is active
            // (enabling) or while in fake 2D (entering). Unity's camera is in its 2D view at this point, so the
            // real 3D view has to be taken from what Unity remembered when its 2D mode was entered.
            bool leftUnity2D = false;
            if ((enabling || entering2D) && sv.in2DMode)
            {
                CaptureUnity3DView(sv, from.sceneZRotation);
                sv.in2DMode = false;
                leftUnity2D = true;
            }

            // The projection is not set directly (that snaps), it is handed to LookAt below,
            // which blends perspective <-> orthographic together with the rotation, like Unity's own 2D toggle.
            // Coming from Unity's 2D the camera stays orthographic, the toolkit continues in its own 2D mode.
            bool targetOrthographic = leftUnity2D || sv.orthographic;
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
                if (hasUnity3DView)
                {
                    // Entered from Unity's 2D mode: remember the 3D view from before Unity's 2D, not Unity's 2D view
                    SaveFake2DSettings(sv, unity3DOrthographic);
                    SaveView(sv.pivot, unity3DRotation, sv.size, unity3DSceneZ);
                    hasUnity3DView = false;
                }
                else
                {
                    SaveFake2DSettings(sv, sv.orthographic);
                    SaveView(sv.pivot, baseRotation, sv.size, from.sceneZRotation);
                }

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

            // Leaving fake 2D straight into Unity's own 2D mode: either Unity's 2D was switched on while in fake 2D,
            // or the tool gets disabled and the Scene View was in Unity's 2D mode before the tool was enabled
            bool intoUnity2D = leaving2D && (sv.in2DMode || (disabling && WasInUnity2DMode));

            if (intoUnity2D)
            {
                SnapIntoUnity2DMode(sv, target, targetOrthographic);
            }
            else
            {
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
            }

            if (!string.IsNullOrEmpty(notificationMessage))
            {
                sv.ShowNotification(new GUIContent(notificationMessage), 1.5f);
            }
            sv.Repaint();
        }

        /// <summary>
        /// Unity remembers the 3D view (rotation and projection) at the moment its 2D mode is entered and returns to it
        /// when 2D is left. If Unity's 2D was entered from fake 2D, it remembered the orthographic fake 2D view,
        /// so leaving Unity's 2D later ended up orthographic instead of perspective.
        /// This re-enters Unity's 2D from the restored 3D view, so that one is remembered instead,
        /// and snaps without animating, so the 2D view on screen does not visibly change.
        /// </summary>
        private static void SnapIntoUnity2DMode(SceneView sv, Quaternion rotation3D, bool orthographic3D)
        {
            Vector3 pivot = sv.pivot;
            float size = sv.size;

            // Instantly put the camera into the 3D view Unity should return to
            sv.in2DMode = false;
            sv.LookAt(pivot, rotation3D, size, orthographic3D, true);

            // Unity stores that view now, then snap to its 2D view right away (Unity's 2D looks along +Z with world up)
            sv.in2DMode = true;
            sv.LookAt(pivot, Quaternion.identity, size, true, true);

            ClearPendingRotation();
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

        /// <summary>
        /// Stores the 3D view Unity remembered when its 2D mode was entered (Unity returns to it when leaving 2D)
        /// </summary>
        private static void CaptureUnity3DView(SceneView sv, float sceneZRotation)
        {
            hasUnity3DView = true;
            unity3DRotation = sv.lastSceneViewRotation;
            unity3DSceneZ = sceneZRotation;

            // Unity keeps the remembered projection private. If it can't be read, assume perspective
            unity3DOrthographic = LastSceneViewOrthoField != null && LastSceneViewOrthoField.GetValue(sv) is bool ortho && ortho;
        }

        private static void SaveFake2DSettings(SceneView sv, bool orthographic)
        {
            EditorPrefs.SetBool(Keys.ORTHOGRAPHIC, orthographic);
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
