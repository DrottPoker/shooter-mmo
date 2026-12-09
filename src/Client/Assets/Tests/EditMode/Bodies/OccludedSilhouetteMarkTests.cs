using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // OccludedSilhouette.Mark marks the renderers of a character for the silhouette that shows it
    // where something hides it; see docs/UNITY_CLIENT_ARCHITECTURE.md, Occluded Character
    // Silhouette.
    public sealed class OccludedSilhouetteMarkTests
    {
        private const uint OtherBits = (1u << 0) | (1u << 3);

        [Test]
        public void MarkSetsTheBitOnEveryMeshAndSkinnedRendererBelowTheRootAndKeepsTheirOtherBits()
        {
            var root = new GameObject("Root");
            var outside = new GameObject("Outside");
            try
            {
                var own = root.AddComponent<MeshRenderer>();
                var child = new GameObject("Child");
                child.transform.SetParent(root.transform, false);
                var skinned = child.AddComponent<SkinnedMeshRenderer>();
                skinned.renderingLayerMask = OtherBits;
                var hidden = new GameObject("Hidden");
                hidden.transform.SetParent(child.transform, false);
                hidden.SetActive(false);
                var disabled = hidden.AddComponent<MeshRenderer>();
                disabled.enabled = false;
                var effect = new GameObject("Effect");
                effect.transform.SetParent(root.transform, false);
                var line = effect.AddComponent<LineRenderer>();
                var other = outside.AddComponent<MeshRenderer>();

                OccludedSilhouette.Mark(root.transform);

                Assert.That(OccludedSilhouette.IsMarked(own), Is.True);
                Assert.That(OccludedSilhouette.IsMarked(skinned), Is.True);
                Assert.That(OccludedSilhouette.IsMarked(disabled), Is.True, "a renderer that is off now may draw later");
                Assert.That(skinned.renderingLayerMask, Is.EqualTo(OtherBits | OccludedSilhouette.RenderingLayer));
                Assert.That(OccludedSilhouette.IsMarked(line), Is.False, "an effect is no part of the character");
                Assert.That(OccludedSilhouette.IsMarked(other), Is.False);

                // Marking again changes nothing.
                OccludedSilhouette.Mark(root.transform);
                Assert.That(skinned.renderingLayerMask, Is.EqualTo(OtherBits | OccludedSilhouette.RenderingLayer));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(outside);
            }
        }

        [Test]
        public void MarkWithoutARootDoesNothing()
        {
            Assert.DoesNotThrow(() => OccludedSilhouette.Mark(null));
        }

        // A body draws its parts, garments, hair, and held items as one combined renderer, which a
        // change of its outfit or held item keeps, so the bit stays with every look.
        [Test]
        public void AMarkedBodyKeepsTheBitOnItsCombinedRendererThroughEveryChangeOfItsOutfit()
        {
            foreach (var body in WardrobePreview.Bodies())
            {
                using (var preview = new WardrobePreview(body))
                {
                    OccludedSilhouette.Mark(preview.Body.transform);
                    var renderer = preview.Body.GetComponent<PlayerBodyAppearance>().CombinedRenderer;
                    Assert.That(renderer, Is.Not.Null, body.Name);
                    foreach (var part in preview.Body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        Assert.That(OccludedSilhouette.IsMarked(part), Is.True, body.Name + " " + part.name);
                    }

                    preview.Wear(new[] { "WoolRobe", "WoolCloak", "DarkBrownHair" }, null, new[] { "IronSword" });
                    preview.Wear(new string[0]);
                    Assert.That(preview.Body.GetComponent<PlayerBodyAppearance>().CombinedRenderer, Is.SameAs(renderer), body.Name);
                    Assert.That(OccludedSilhouette.IsMarked(renderer), Is.True, body.Name);
                }
            }
        }
    }
}
