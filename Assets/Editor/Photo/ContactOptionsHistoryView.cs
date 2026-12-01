using System;
using System.Globalization;
using AnimalGame.Animals.Communication;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.Editor
{
    internal sealed class ContactOptionsHistoryView : VisualElement
    {
        private const string DateFormat = "yyyy-MM-dd";
        private const string ClockFormat = "H:mm";
        internal const string FormatHint = "Enter HH:mm to keep the current date, or yyyy-MM-dd with an optional HH:mm.";
        private static readonly string[] DateFormats = { DateFormat, DateFormat + " " + ClockFormat };

        private readonly Label contactName = new();
        private readonly Button update;
        private readonly ScrollView rows = new();
        private ContactOptions options;

        public ContactOptionsHistoryView()
        {
            style.flexGrow = 1;
            contactName.style.unityFontStyleAndWeight = FontStyle.Bold;
            Add(contactName);
            update = new Button(UpdateHistory) { text = "Update History" };
            update.SetEnabled(false);
            Add(update);
            rows.style.flexGrow = 1;
            Add(rows);
        }

        public void Load(string name, ContactOptions asset)
        {
            contactName.text = name;
            options = asset;
            update.SetEnabled(true);
            Refresh();
        }

        public void Refresh()
        {
            rows.Clear();
            if (options == null) return;
            if (options.HistoryEntryNodeId == 0)
                rows.Add(new Label("Set a history entry node.") { style = { whiteSpace = WhiteSpace.Normal } });
            int index = 0;
            foreach (int nodeId in options.GetHistoryNodeIds())
            {
                var node = options.GetNode(nodeId);
                if (node.IsArchiveGap)
                {
                    rows.Add(new Label($"#{nodeId}  Archive Gap\n{FormatGapDates(node)}")
                        { style = { whiteSpace = WhiteSpace.Normal, marginBottom = 6 } });
                    continue;
                }
                if (index < options.HistoryDates.Count) AddDateRow(options, index, nodeId);
                index++;
            }
        }

        internal static string FormatGapDates(ContactMessageNode node) =>
            $"{FormatTimestamp(node.GapStartDate)} – {FormatTimestamp(node.GapEndDate)}";

        private void AddDateRow(ContactOptions asset, int index, int nodeId)
        {
            var date = asset.HistoryDates[index];
            var row = new VisualElement();
            row.style.marginBottom = 6;
            var dateLine = new VisualElement();
            dateLine.style.flexDirection = FlexDirection.Row;
            dateLine.style.alignItems = Align.Center;
            row.Add(dateLine);

            var title = new Label($"#{nodeId}");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = Color.black;
            title.style.backgroundColor = (Color)new Color32(211, 211, 211, 255);
            title.style.paddingLeft = 3;
            title.style.paddingRight = 3;
            title.style.flexShrink = 0;
            title.style.marginRight = 3;
            dateLine.Add(title);

            var field = new TextField { isDelayed = true, tooltip = FormatHint };
            field.style.flexGrow = 1;
            field.style.minWidth = 0;
            field.SetValueWithoutNotify(FormatTimestamp(date.GameTime));
            dateLine.Add(field);

            var error = new Label(FormatHint);
            error.style.whiteSpace = WhiteSpace.Normal;
            error.style.display = DisplayStyle.None;
            row.Add(error);
            field.RegisterValueChangedCallback(evt =>
            {
                if (!TryParseTimestamp(evt.newValue, date.GameTime, out var time))
                {
                    field.SetValueWithoutNotify(FormatTimestamp(date.GameTime));
                    error.style.display = DisplayStyle.Flex;
                    return;
                }
                error.style.display = DisplayStyle.None;
                field.SetValueWithoutNotify(FormatTimestamp(time));
                if (time == date.GameTime) return;
                Undo.RecordObject(asset, "Edit Contact History Date");
                asset.SetHistoryDate(index, time);
                Save(asset);
            });
            rows.Add(row);
        }

        private void UpdateHistory()
        {
            Undo.RecordObject(options, "Update Contact History");
            options.UpdateHistory();
            Save(options);
            Refresh();
        }

        internal static bool TryParseTimestamp(string input, DateTime current, out DateTime value)
        {
            if (DateTime.TryParseExact(input, ClockFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out var clock))
            {
                value = current.Date + clock.TimeOfDay;
                return true;
            }
            return DateTime.TryParseExact(input, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out value);
        }

        internal static string FormatTimestamp(DateTime time) =>
            time.ToString(time.TimeOfDay == TimeSpan.Zero ? DateFormat : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        private static void Save(ContactOptions asset)
        {
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }
    }

    internal static class ContactDurationInput
    {
        public const string DateFormat = "yyyy-MM-dd HH:mm:ss";
        private static readonly string[] InputFormats = { DateFormat, "yyyy-MM-dd HH:mm" };

        public static void Bind(TextField field, Label error, Func<DateTime> read, Action<DateTime> write)
        {
            field.isDelayed = true;
            field.tooltip = DateFormat;
            field.SetValueWithoutNotify(Format(read()));
            error.text = $"Use {DateFormat}.";
            error.style.whiteSpace = WhiteSpace.Normal;
            error.style.display = DisplayStyle.None;
            field.RegisterValueChangedCallback(evt =>
            {
                DateTime previous = read();
                bool valid = DateTime.TryParseExact(evt.newValue, InputFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime time);
                field.SetValueWithoutNotify(Format(valid ? time : previous));
                error.style.display = valid ? DisplayStyle.None : DisplayStyle.Flex;
                if (valid && time != previous) write(time);
            });
        }

        private static string Format(DateTime time) => time.ToString(DateFormat, CultureInfo.InvariantCulture);
    }
}
