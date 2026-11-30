using AnimalGame.Animals;
using UnityEditor;
using UnityEngine;

namespace AnimalGame.Editor
{
    public sealed class AnimalInfoPhotoEditorWindow : EditorWindow
    {
        private const string LibraryPath = "Assets/Data/Animals/AnimalInfoLibrary.asset";
        private const float SidebarWidth = 235f;
        private const float EditButtonWidth = 46f;
        private const float HandleSize = 8f;
        private static readonly Color CropColor = new Color32(212, 184, 84, 255);
        private static float RowHeight => EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

        private AnimalInfoLibrary library;
        [SerializeField] private AnimalInfo selected;
        private Rect startCrop, dragCrop;
        private Vector2 startMouse, resizeDirection;

        [MenuItem("Animal Game/Animals/Info Photo Editor")]
        private static void Open() => GetWindow<AnimalInfoPhotoEditorWindow>("Info Photo Editor");

        private void OnEnable()
        {
            library = AssetDatabase.LoadAssetAtPath<AnimalInfoLibrary>(LibraryPath);
            UpdateMinimumSize();
            Undo.undoRedoPerformed += Repaint;
        }

        private void OnDisable() => Undo.undoRedoPerformed -= Repaint;

        private void OnProjectChange() => UpdateMinimumSize();

        private void UpdateMinimumSize() =>
            minSize = new Vector2(570, Mathf.Max(350, (library != null ? library.Animals.Count : 0) * RowHeight + 20));

        private void OnGUI()
        {
            if (library == null)
            {
                EditorGUILayout.HelpBox($"Animal Info Library is missing at {LibraryPath}", MessageType.Error);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(SidebarWidth), GUILayout.ExpandHeight(true)))
                {
                    foreach (var animal in library.Animals)
                    {
                        Rect row = GUILayoutUtility.GetRect(0, RowHeight, GUILayout.ExpandWidth(true));
                        var edit = new Rect(row.xMax - EditButtonWidth, row.y, EditButtonWidth, EditorGUIUtility.singleLineHeight);
                        var label = new Rect(row.x, row.y, edit.xMin - row.x - 4, edit.height);
                        string name = animal.photo != null ? animal.photo.DisplayName : ObjectNames.NicifyVariableName(animal.Species.ToString());
                        EditorGUI.LabelField(label, name);
                        if (GUI.Button(edit, "Edit")) selected = animal.info;
                    }
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                {
                    if (selected != null && selected.Illustration != null) DrawIllustration();
                }
            }
        }

        private void DrawIllustration()
        {
            var texture = selected.Illustration;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            bool dragging = GUIUtility.hotControl == control;
            Rect crop = dragging ? dragCrop : selected.GetIllustrationCrop();

            using (new EditorGUI.DisabledScope(dragging))
            {
                Vector2 center = DrawVector("Center (px)", "X", "Y", crop.center);
                Vector2 size = DrawVector("Size (px)", "W", "H", crop.size);
                if (center != crop.center || size != crop.size)
                {
                    float side = size.x != crop.width ? size.x : size.y;
                    StoreCrop(center, side);
                    crop = selected.GetIllustrationCrop();
                }
            }

            Rect area = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float scale = Mathf.Min((area.width - 12) / texture.width, (area.height - 12) / texture.height);
            if (scale <= 0) return;
            var imageSize = new Vector2(texture.width, texture.height) * scale;
            var image = new Rect(area.center - imageSize * .5f, imageSize);
            var frame = new Rect(image.x + crop.x * scale, image.yMax - crop.yMax * scale, crop.width * scale, crop.height * scale);

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(area, new Color(.12f, .12f, .12f));
                GUI.DrawTexture(image, texture);
                var shade = new Color(0, 0, 0, .55f);
                EditorGUI.DrawRect(Rect.MinMaxRect(image.xMin, image.yMin, image.xMax, frame.yMin), shade);
                EditorGUI.DrawRect(Rect.MinMaxRect(image.xMin, frame.yMax, image.xMax, image.yMax), shade);
                EditorGUI.DrawRect(Rect.MinMaxRect(image.xMin, frame.yMin, frame.xMin, frame.yMax), shade);
                EditorGUI.DrawRect(Rect.MinMaxRect(frame.xMax, frame.yMin, image.xMax, frame.yMax), shade);
                Handles.DrawSolidRectangleWithOutline(frame, Color.clear, CropColor);
            }

            EditorGUIUtility.AddCursorRect(frame, MouseCursor.Pan);
            Vector2 corner = Vector2.zero;
            for (int i = 0; i < 4; i++)
            {
                bool left = (i & 1) == 0, top = i < 2;
                var point = new Vector2(left ? frame.xMin : frame.xMax, top ? frame.yMin : frame.yMax);
                var handle = new Rect(point - Vector2.one * (HandleSize * .5f), Vector2.one * HandleSize);
                if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(handle, CropColor);
                EditorGUIUtility.AddCursorRect(handle, left == top ? MouseCursor.ResizeUpLeft : MouseCursor.ResizeUpRight);
                if (handle.Contains(Event.current.mousePosition)) corner = new Vector2(left ? -1 : 1, top ? 1 : -1);
            }
            HandleDrag(control, dragging, frame, crop, corner, scale);
        }

        private static Vector2 DrawVector(string label, string first, string second, Vector2 values)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                GUILayout.Label(first, GUILayout.Width(14));
                float x = EditorGUILayout.DelayedFloatField(values.x);
                GUILayout.Label(second, GUILayout.Width(14));
                float y = EditorGUILayout.DelayedFloatField(values.y);
                return new Vector2(x, y);
            }
        }

        private void HandleDrag(int control, bool dragging, Rect frame, Rect crop, Vector2 corner, float scale)
        {
            Event evt = Event.current;
            if (evt.type == EventType.MouseDown && evt.button == 0 && (corner != Vector2.zero || frame.Contains(evt.mousePosition)))
            {
                GUIUtility.keyboardControl = 0;
                GUIUtility.hotControl = control;
                startMouse = evt.mousePosition;
                startCrop = dragCrop = crop;
                resizeDirection = corner;
                evt.Use();
            }
            else if (dragging && evt.type == EventType.MouseDrag)
            {
                Vector2 delta = evt.mousePosition - startMouse;
                delta = new Vector2(delta.x, -delta.y) / scale;
                if (resizeDirection == Vector2.zero)
                    dragCrop = selected.ClampIllustrationCrop(startCrop.center + delta, startCrop.width);
                else
                {
                    Vector2 anchor = startCrop.center - resizeDirection * (startCrop.width * .5f);
                    var texture = selected.Illustration;
                    float maxWidth = resizeDirection.x > 0 ? texture.width - anchor.x : anchor.x;
                    float maxHeight = resizeDirection.y > 0 ? texture.height - anchor.y : anchor.y;
                    float side = Mathf.Clamp(startCrop.width + Vector2.Dot(delta, resizeDirection) * .5f, 1, Mathf.Min(maxWidth, maxHeight));
                    dragCrop = selected.ClampIllustrationCrop(anchor + resizeDirection * (side * .5f), side);
                }
                evt.Use();
                Repaint();
            }
            else if (dragging && evt.type == EventType.MouseUp && evt.button == 0)
            {
                GUIUtility.hotControl = 0;
                StoreCrop(dragCrop.center, dragCrop.width);
                evt.Use();
                Repaint();
            }
        }

        private void StoreCrop(Vector2 center, float side)
        {
            Rect crop = selected.ClampIllustrationCrop(center, side);
            if (crop == selected.GetIllustrationCrop()) return;
            Undo.RecordObject(selected, "Edit Illustration Crop");
            selected.SetIllustrationCrop(crop.center, crop.width);
            EditorUtility.SetDirty(selected);
            AssetDatabase.SaveAssetIfDirty(selected);
        }
    }
}
