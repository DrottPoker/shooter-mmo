using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Mmorpg.Client.Editor
{
    internal sealed partial class WorldBuilderPlacement
    {
        private readonly VegetationBrush vegetation = new VegetationBrush();
        private VegetationPreset preset;
        private bool eraseVegetation;
        private bool eraseStroke;

        private void VegetationOptions()
        {
            vegetation.layer = tool == Tool.Grass ? VegetationLayer.Grass
                : tool == Tool.Flowers ? VegetationLayer.Flowers : VegetationLayer.Mixed;
            var actions = Row();
            var paint = new Button { text = "Paint", name = "vegetation-paint" };
            var erase = new Button { text = "Erase", name = "vegetation-erase" };
            actions.Add(paint);
            actions.Add(erase);
            paint.clicked += () => { eraseVegetation = false; Highlight(actions, paint); };
            erase.clicked += () => { eraseVegetation = true; Highlight(actions, erase); };
            Highlight(actions, eraseVegetation ? erase : paint);
            options.Add(actions);
            Hint("Drag to set density. Hold Shift to erase the selected layer. Ctrl+Z undoes a stroke.");

            var presets = new EnumField("Preset", preset) { name = "vegetation-preset" };
            presets.RegisterValueChangedCallback(change =>
            {
                preset = (VegetationPreset)change.newValue;
                vegetation.SetPreset(preset);
                options.Clear();
                VegetationOptions();
            });
            options.Add(presets);
            if (preset == VegetationPreset.Lawn && tool == Tool.Mixed)
            {
                Hint("Lawn starts at 0% flowers. Choose Grass to keep existing flowers.");
            }
            if (tool != Tool.Grass)
            {
                var flower = new EnumField("Flower type", vegetation.flower) { name = "flower-type" };
                flower.RegisterValueChangedCallback(change => vegetation.flower = (FlowerChoice)change.newValue);
                options.Add(flower);
            }

            Slider("Radius (m)", 0.5f, 32f, vegetation.radius, value => vegetation.radius = value);
            Slider("Hardness %", 0f, 100f, vegetation.hardness * 100f, value => vegetation.hardness = value / 100f);
            if (tool != Tool.Flowers)
            {
                Slider("Grass %", 0f, 100f, vegetation.density * 100f, value => vegetation.density = value / 100f);
                Slider("Short fill %", 0f, 100f, vegetation.shortFill * 100f, value => vegetation.shortFill = value / 100f);
            }

            if (tool != Tool.Grass)
            {
                Slider("Flowers %", 0f, 100f, vegetation.flowerDensity * 100f, value => vegetation.flowerDensity = value / 100f);
            }

            Slider("Height (cm)", 3f, 60f, vegetation.height * 100f, value => vegetation.height = value / 100f);
            Slider("Width (mm)", 4f, 70f, vegetation.width * 1000f, value => vegetation.width = value / 1000f);
            Slider("Variation %", 0f, 100f, vegetation.variation * 100f, value => vegetation.variation = value / 100f);
            var tint = new ColorField("Leaf tint") { value = vegetation.tint, showAlpha = false };
            tint.RegisterValueChangedCallback(change => vegetation.tint = change.newValue);
            options.Add(tint);
            Option("Follow ground tint", vegetation.followGround, value => vegetation.followGround = value);
            Option("Wind", vegetation.wind, value => vegetation.wind = value);
            Option("Avoid water", vegetation.avoidWater, value => vegetation.avoidWater = value);
            Option("Avoid roads", vegetation.avoidRoads, value => vegetation.avoidRoads = value);
        }

        private void Option(string label, bool initial, System.Action<bool> set)
        {
            var toggle = new Toggle(label) { value = initial };
            toggle.RegisterValueChangedCallback(change => set(change.newValue));
            options.Add(toggle);
        }

        private void DrawVegetationPreview(Vector3 point)
        {
            var erase = stroke.Count > 0 ? eraseStroke : eraseVegetation || Event.current.shift;
            using (new Handles.DrawingScope(erase ? new Color(1f, 0.36f, 0.22f) : WorldBuilderHandles.AddColor))
            {
                Handles.DrawWireDisc(point, Vector3.up, vegetation.radius);
                Handles.DrawWireDisc(point, Vector3.up, vegetation.radius * vegetation.hardness);
                if (stroke.Count > 0)
                {
                    Handles.DrawAAPolyLine(3f, stroke.Append(point).ToArray());
                    foreach (var sample in stroke)
                    {
                        Handles.DrawWireDisc(sample, Vector3.up, vegetation.radius);
                    }
                }
            }
        }
    }
}
