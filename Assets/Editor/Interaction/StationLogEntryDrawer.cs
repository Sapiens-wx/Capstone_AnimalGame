using AnimalGame.World;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace AnimalGame.Editor
{
    [CustomPropertyDrawer(typeof(StationLogEntry))]
    public sealed class StationLogEntryDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var foldout = new Foldout { text = property.displayName, bindingPath = property.propertyPath };
            var kind = property.FindPropertyRelative(nameof(StationLogEntry.kind));
            foldout.Add(new PropertyField(kind, "Entry Type"));

            var log = new VisualElement();
            log.Add(new PropertyField(property.FindPropertyRelative(nameof(StationLogEntry.id))));
            log.Add(new PropertyField(property.FindPropertyRelative(nameof(StationLogEntry.title))));
            log.Add(new PropertyField(property.FindPropertyRelative(nameof(StationLogEntry.timestamp))));
            log.Add(new PropertyField(property.FindPropertyRelative(nameof(StationLogEntry.body))));
            foldout.Add(log);

            var range = new VisualElement();
            range.Add(new PropertyField(property.FindPropertyRelative(nameof(StationLogEntry.startDate))));
            range.Add(new PropertyField(property.FindPropertyRelative(nameof(StationLogEntry.endDate))));
            foldout.Add(range);

            void ShowFields(SerializedProperty entryKind)
            {
                bool damaged = entryKind.intValue == (int)StationLogEntryKind.DamagedRange;
                log.style.display = damaged ? DisplayStyle.None : DisplayStyle.Flex;
                range.style.display = damaged ? DisplayStyle.Flex : DisplayStyle.None;
            }

            ShowFields(kind);
            foldout.TrackPropertyValue(kind, ShowFields);
            return foldout;
        }
    }
}
