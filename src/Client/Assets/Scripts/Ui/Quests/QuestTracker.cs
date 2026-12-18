using System;
using System.Collections.Generic;
using System.Text;
using Mmorpg.Client.Quests;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A non-interactive list below Social. Reuse its lines across progress updates.
    public sealed class QuestTracker
    {
        public const string PanelName = "QuestTracker";
        public const int MaximumShownQuests = 6;

        private readonly UiTheme theme;
        private readonly TextCatalog texts;
        private readonly List<Line> lines = new List<Line>();
        private int used;

        public QuestTracker(UiTheme theme, TextCatalog texts, RectTransform parent)
        {
            this.texts = texts ?? throw new ArgumentNullException(nameof(texts));
            this.theme = theme;
            Panel = (RectTransform)UiFactory.Column(parent, PanelName, 2f).transform;
            HudLayout.PlaceTracker(Panel, theme);
            var fitter = Panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            Panel.gameObject.SetActive(false);
        }

        public RectTransform Panel { get; }

        public string Text
        {
            get
            {
                var result = new StringBuilder();
                for (var index = 0; index < used; index++)
                {
                    if (index > 0)
                    {
                        result.Append('\n');
                    }

                    var line = lines[index];
                    if (line.Marker.gameObject.activeSelf)
                    {
                        result.Append("  ");
                    }

                    result.Append(line.Label.text);
                    if (line.Count.gameObject.activeSelf)
                    {
                        result.Append(' ').Append(line.Count.text);
                    }
                }

                return result.ToString();
            }
        }

        public void Refresh(QuestClientState state, Func<string, int> carriedCount)
        {
            // Keep the same character's lines while the log reloads.
            if (state != null && state.Status == QuestClientStatus.Loading && state.Revision >= 0)
            {
                return;
            }

            var active = QuestLogModel.Active(state, carriedCount);
            used = 0;
            Panel.gameObject.SetActive(active.Count > 0);
            for (var index = 0; index < active.Count && index < MaximumShownQuests; index++)
            {
                var entry = active[index];
                Show(entry.Quest.Title, theme.TitleColor, heading: true);
                if (entry.IsReady)
                {
                    Show(texts.Get("ui/quests/tracker-ready"), theme.GoldTextColor, objective: true);
                    continue;
                }

                foreach (var line in entry.Objectives)
                {
                    Show(line.Objective.Text, line.IsComplete ? theme.MutedTextColor : theme.TextColor,
                        objective: true, count: line.Counter);
                }
            }

            if (active.Count > MaximumShownQuests)
            {
                Show(texts.Format("ui/quests/tracker-more",
                    MessageArgument.Text("count", (active.Count - MaximumShownQuests).ToString())), theme.MutedTextColor);
            }

            for (var index = used; index < lines.Count; index++)
            {
                lines[index].Row.gameObject.SetActive(false);
            }
        }

        private void Show(string value, Color color, bool heading = false, bool objective = false, string count = null)
        {
            if (used == lines.Count)
            {
                lines.Add(new Line(Panel, theme));
            }

            var line = lines[used++];
            line.Row.gameObject.SetActive(true);
            line.Row.padding.top = heading && used > 1 ? Mathf.RoundToInt(theme.SectionSpacing) : 0;
            line.Marker.gameObject.SetActive(objective);
            line.Marker.color = color;
            line.Label.fontSize = heading ? theme.QuestTitleSize : theme.BodySize;
            line.Label.fontStyle = heading ? FontStyles.Bold : FontStyles.Normal;
            line.Label.color = color;
            line.Label.text = value;
            line.Count.gameObject.SetActive(count != null);
            line.Count.text = count ?? string.Empty;
            line.Count.color = color;
        }

        private sealed class Line
        {
            public readonly HorizontalLayoutGroup Row;
            public readonly Image Marker;
            public readonly TextMeshProUGUI Label;
            public readonly TextMeshProUGUI Count;

            public Line(Transform parent, UiTheme theme)
            {
                Row = UiFactory.Row(parent, "Line", -1f, theme.ControlGap);
                Row.childForceExpandHeight = false;
                Marker = UiFactory.Image(Row.transform, "Objective", theme.SlotHighlight, theme.TextColor);
                UiFactory.Layout(Marker, theme.SmallSize, theme.SmallSize, 0f);
                Label = UiFactory.BodyText(theme, Row.transform, "Label", theme.BodySize, theme.TextColor, TextAlignmentOptions.Left);
                Label.richText = false;
                Label.parseCtrlCharacters = false;
                Label.textWrappingMode = TextWrappingModes.Normal;
                UiFactory.Layout(Label, 0f, flexibleWidth: 1f).minWidth = 0f;
                Count = UiFactory.BodyText(theme, Row.transform, "Count", theme.BodySize, theme.TextColor, TextAlignmentOptions.Right);
                HudText.Floating(Label);
                HudText.Floating(Count);
            }
        }
    }
}
