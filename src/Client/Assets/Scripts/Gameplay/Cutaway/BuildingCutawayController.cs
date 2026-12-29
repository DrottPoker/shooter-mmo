using System.Collections.Generic;
using Mmorpg.Client.Core;
using Mmorpg.Client.Worlds;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Gameplay
{
    // Opens the buildings that the local player's character stands in or that stand in the
    // camera's way, and the underground rooms it stands in, as Buildings And Underground in
    // docs/GAME_DESIGN.md decides. Each frame it asks the player's camera for this frame's pose,
    // BuildingCutawayDecision and RoomCutawayDecision decide from the character's rendered
    // position, the camera's focus, and the position the camera wants which buildings and rooms
    // are open and which of their parts are hidden, and this controller shows it. The camera
    // resolves its collision later in the same frame, with the passable parts out of its way. A
    // part is a storey root, a wall's cut root, or a room piece's cut root, with the renderers,
    // colliders, and lights below it, found once: the buildings' parts first, then the rooms'.
    // A part below another part of a building is hidden and passable with it.
    // The colliders of a passable part go off at once, so the camera and the pointer pass it: a
    // hidden part, and a storey that shows early above the one the character stands on, whose
    // floor, railings, and props would otherwise come between the camera and the character. A
    // hidden part's renderers fade away over BuildingCutawayRules.FadeSeconds through runtime
    // copies of their materials on the cutaway fade shader, then draw only their shadows, still
    // on those copies, so hiding a part never changes the light inside the building and the
    // faces it uncovers stay in its shadow. The lights of a hidden part that were on go off, so
    // a torch on a cut wall does not keep lighting the room, and come back on with the part.
    // Shown, a part is back on its original materials. Disabled or destroyed, or without a
    // local player, it shows everything again at once.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(PresentationExecutionOrder.Cutaway)]
    public sealed class BuildingCutawayController : MonoBehaviour
    {
        // The only shader whose materials fade; a part on any other material appears and
        // disappears when its fade ends.
        public const string FadingShaderName = "Universal Render Pipeline/Lit";

        public const string FadeProperty = "_CutawayFade";

        private static readonly int FadePropertyId = Shader.PropertyToID(FadeProperty);

        private readonly List<CutawayBox> hiddenBoxes = new List<CutawayBox>();
        private WorldCutaway state = new WorldCutaway();
        private LocalPlayerSource localPlayer;
        private BuildingCutawayDecision decision = new BuildingCutawayDecision(null);
        private RoomCutawayDecision roomDecision = new RoomCutawayDecision(null);
        private Part[] parts = new Part[0];
        private Shader fadeShader;

        // Whether a part may still be on its way to its look.
        private bool changing;

        // Whether a part is hidden or not fully visible.
        private bool showsAnyCut;

        private enum PartLook
        {
            Visible,
            Fading,
            Hidden
        }

        // What is hidden now; the World scene's readers share it.
        public WorldCutaway State
        {
            get { return state; }
        }

        public BuildingCutawayDecision Decision
        {
            get { return decision; }
        }

        // The rooms' decision; its part n is the controller's part Decision.PartCount + n.
        public RoomCutawayDecision Rooms
        {
            get { return roomDecision; }
        }

        // Whether parts fade, which needs the cutaway fade shader.
        public bool CanFade
        {
            get { return fadeShader != null && fadeShader.isSupported; }
        }

        // The buildings' parts in their decision's order, then the rooms' parts in theirs.
        public int PartCount
        {
            get { return parts.Length; }
        }

        public Transform PartRoot(int part)
        {
            return parts[part].Root;
        }

        // Whether the part is hidden, by itself or with the part above it.
        public bool IsPartHidden(int part)
        {
            return parts[part].Hidden;
        }

        // Whether the part's colliders are off, by itself or with the part above it.
        public bool IsPartPassable(int part)
        {
            return parts[part].Passable;
        }

        // 1 while the part is fully visible, 0 once it is hidden, and between while it fades.
        public float PartVisibility(int part)
        {
            return parts[part].Visibility;
        }

        // Called by the composition root before the component is activated, with the World scene's
        // buildings and rooms. A building or a room that does not validate is left out with a
        // warning.
        public void Initialize(
            WorldCutaway cutaway,
            LocalPlayerSource player,
            IReadOnlyList<BuildingCutaway> buildings,
            IReadOnlyList<RoomCutaway> rooms,
            Shader cutawayFadeShader)
        {
            ShowEverything();
            DestroyFadeMaterials();
            state = cutaway ?? new WorldCutaway();
            localPlayer = player;
            fadeShader = cutawayFadeShader;
            var valid = new List<BuildingCutaway>();
            for (var index = 0; buildings != null && index < buildings.Count; index++)
            {
                var building = buildings[index];
                if (building == null)
                {
                    continue;
                }

                if (building.TryValidate(out var error))
                {
                    valid.Add(building);
                }
                else
                {
                    ClientLog.Warning(
                        ClientLogCategory.Client,
                        "The building " + building.name + " does not open: " + error);
                }
            }

            var validRooms = new List<RoomCutaway>();
            for (var index = 0; rooms != null && index < rooms.Count; index++)
            {
                var room = rooms[index];
                if (room == null)
                {
                    continue;
                }

                if (room.TryValidate(out var error))
                {
                    validRooms.Add(room);
                }
                else
                {
                    ClientLog.Warning(
                        ClientLogCategory.Client,
                        "The room " + room.name + " does not open: " + error);
                }
            }

            decision = new BuildingCutawayDecision(valid);
            roomDecision = new RoomCutawayDecision(validRooms);
            parts = CollectParts(decision, roomDecision);
        }

        // Keep the surface bindings and the WorldCutaway shared by all readers.
        public void SetStreamedRoom(RoomCutaway room)
        {
            ShowEverything();
            DestroyFadeMaterials(decision.PartCount);
            roomDecision = new RoomCutawayDecision(room != null ? new[] { room } : null);
            var next = new Part[decision.PartCount + roomDecision.PartCount];
            System.Array.Copy(parts, next, decision.PartCount);
            if (room != null)
            {
                var roomParts = CollectParts(new BuildingCutawayDecision(null), roomDecision);
                System.Array.Copy(roomParts, 0, next, decision.PartCount, roomParts.Length);
            }

            parts = next;
        }

        private void LateUpdate()
        {
            var player = localPlayer != null ? localPlayer.Controller : null;
            if (player == null)
            {
                ShowEverything();
                return;
            }

            var position = player.transform.position;
            var playerCamera = player.PlayerCamera;
            if (playerCamera == null)
            {
                Present(position, position, position, Time.unscaledDeltaTime);
                return;
            }

            playerCamera.DecidePose();
            Present(position, playerCamera.FocusPosition, playerCamera.DesiredPosition, Time.unscaledDeltaTime);
        }

        private void OnDisable()
        {
            ShowEverything();
        }

        private void OnDestroy()
        {
            ShowEverything();
            DestroyFadeMaterials();
        }

        // Decides and shows one frame for the character's rendered position, the point the camera
        // orbits, and the position the camera wants, and moves every fade and the time a room's
        // piece stays cut by the frame's time.
        public void Present(Vector3 characterPosition, Vector3 cameraFocus, Vector3 cameraPosition, float deltaTime)
        {
            var changed = decision.Decide(characterPosition, cameraFocus, cameraPosition);
            changed |= roomDecision.Decide(characterPosition, cameraFocus, cameraPosition, deltaTime);
            if (changed)
            {
                ApplyDecision();
            }

            AdvanceLooks(deltaTime);
        }

        // Closes every building and room and shows every part at once.
        public void ShowEverything()
        {
            var changed = decision.Clear();
            changed |= roomDecision.Clear();
            if (!changed && !showsAnyCut)
            {
                return;
            }

            foreach (var part in parts)
            {
                part.Hidden = false;
                if (part.Passable)
                {
                    part.Passable = false;
                    SetColliders(part, true);
                }

                part.Visibility = 1f;
                SetLook(part, PartLook.Visible);
            }

            showsAnyCut = false;
            changing = false;
            hiddenBoxes.Clear();
            state.Set(decision, false, hiddenBoxes);
        }

        private void ApplyDecision()
        {
            hiddenBoxes.Clear();
            var anyHidden = false;
            var buildingParts = decision.PartCount;
            for (var index = 0; index < parts.Length; index++)
            {
                var part = parts[index];

                // A room's hidden piece is passable; a room has no other passable part.
                var decidedHidden = index < buildingParts
                    ? decision.IsHidden(index)
                    : roomDecision.IsHidden(index - buildingParts);
                var decidedPassable = index < buildingParts ? decision.IsPassable(index) : decidedHidden;
                var hidden = decidedHidden || (part.Parent >= 0 && parts[part.Parent].Hidden);
                part.Hidden = hidden;
                var passable = decidedPassable || (part.Parent >= 0 && parts[part.Parent].Passable);
                if (passable != part.Passable)
                {
                    part.Passable = passable;
                    SetColliders(part, !passable);
                }

                // A storey that shows early is passable but not hidden, so its boxes stay out of
                // the hidden set and a character on it is not concealed.
                if (!hidden)
                {
                    continue;
                }

                anyHidden = true;
                for (var box = 0; box < part.Boxes.Length; box++)
                {
                    hiddenBoxes.Add(part.Boxes[box]);
                }
            }

            changing = true;
            showsAnyCut |= anyHidden;
            state.Set(decision, anyHidden, hiddenBoxes);
        }

        private void AdvanceLooks(float deltaTime)
        {
            if (!changing)
            {
                return;
            }

            var step = CanFade
                ? Mathf.Max(0f, deltaTime) / BuildingCutawayRules.FadeSeconds
                : float.PositiveInfinity;
            var stillChanging = false;
            var anyCut = false;
            foreach (var part in parts)
            {
                var target = part.Hidden ? 0f : 1f;
                part.Visibility = Mathf.MoveTowards(part.Visibility, target, step);
                var look = part.Visibility >= 1f
                    ? PartLook.Visible
                    : part.Visibility <= 0f ? PartLook.Hidden : PartLook.Fading;
                SetLook(part, look);
                if (look == PartLook.Fading)
                {
                    SetFade(part, part.Visibility);
                }

                // A frame without time starts no fade, so the next one must still move it.
                stillChanging |= part.Visibility != target;
                anyCut |= look != PartLook.Visible || part.Hidden;
            }

            changing = stillChanging;
            showsAnyCut = anyCut;
        }

        private void SetLook(Part part, PartLook look)
        {
            if (part.Look == look)
            {
                return;
            }

            // A part that can fade also hides on its copies, whose shadow caster then shadows the
            // faces the part lies flush against; one that cannot keeps its originals.
            var onCopies = look != PartLook.Visible && CanFade;
            SetLights(part, look == PartLook.Hidden);
            if (onCopies)
            {
                EnsureFadeMaterials(part);
                if (look == PartLook.Hidden)
                {
                    SetFade(part, 0f);
                }
            }

            part.Look = look;
            for (var index = 0; index < part.Renderers.Length; index++)
            {
                var renderer = part.Renderers[index];
                if (renderer == null)
                {
                    continue;
                }

                var shadows = part.Shadows[index];
                renderer.sharedMaterials = onCopies ? part.Fades[index] : part.Originals[index];
                if (look == PartLook.Hidden)
                {
                    // A renderer that casts no shadow has nothing left to draw.
                    if (shadows == ShadowCastingMode.Off)
                    {
                        renderer.forceRenderingOff = true;
                    }
                    else
                    {
                        renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                    }

                    continue;
                }

                renderer.shadowCastingMode = shadows;
                renderer.forceRenderingOff = false;
            }
        }

        private static void SetFade(Part part, float visibility)
        {
            for (var index = 0; index < part.FadeMaterials.Count; index++)
            {
                part.FadeMaterials[index].SetFloat(FadePropertyId, visibility);
            }
        }

        // Switches off the part's lights that are on, or back on the ones it switched off.
        private static void SetLights(Part part, bool hidden)
        {
            for (var index = 0; index < part.Lights.Length; index++)
            {
                var light = part.Lights[index];
                if (light == null)
                {
                    continue;
                }

                if (hidden && light.enabled)
                {
                    light.enabled = false;
                    part.LightsSwitchedOff[index] = true;
                }
                else if (!hidden && part.LightsSwitchedOff[index])
                {
                    light.enabled = true;
                    part.LightsSwitchedOff[index] = false;
                }
            }
        }

        private static void SetColliders(Part part, bool enabled)
        {
            for (var index = 0; index < part.Colliders.Length; index++)
            {
                var collider = part.Colliders[index];
                if (collider != null)
                {
                    collider.enabled = enabled;
                }
            }
        }

        // The runtime copies of the part's materials on the fade shader, one per source material,
        // made the first time the part fades or hides.
        private void EnsureFadeMaterials(Part part)
        {
            if (part.Fades != null)
            {
                return;
            }

            var copies = new Dictionary<Material, Material>();
            part.Fades = new Material[part.Originals.Length][];
            for (var index = 0; index < part.Originals.Length; index++)
            {
                var originals = part.Originals[index];
                var fades = new Material[originals.Length];
                for (var slot = 0; slot < originals.Length; slot++)
                {
                    fades[slot] = FadeCopy(originals[slot], copies, part.FadeMaterials);
                }

                part.Fades[index] = fades;
            }
        }

        private Material FadeCopy(Material source, Dictionary<Material, Material> copies, List<Material> made)
        {
            if (source == null
                || !CanFade
                || source.shader == null
                || source.shader.name != FadingShaderName)
            {
                return source;
            }

            if (copies.TryGetValue(source, out var copy))
            {
                return copy;
            }

            copy = new Material(fadeShader)
            {
                name = source.name + " (Cutaway)",
                hideFlags = HideFlags.DontSave
            };
            copy.CopyPropertiesFromMaterial(source);
            copy.SetFloat(FadePropertyId, 1f);
            copies.Add(source, copy);
            made.Add(copy);
            return copy;
        }

        private void DestroyFadeMaterials(int first = 0)
        {
            for (var index = first; index < parts.Length; index++)
            {
                var part = parts[index];
                foreach (var material in part.FadeMaterials)
                {
                    if (material == null)
                    {
                        continue;
                    }

                    if (Application.isPlaying)
                    {
                        Destroy(material);
                    }
                    else
                    {
                        DestroyImmediate(material);
                    }
                }

                part.FadeMaterials.Clear();
                part.Fades = null;
            }
        }

        // Every part, the buildings' first and the rooms' after them, with the renderers, the
        // enabled colliders, and the lights that belong to it and to no part below it.
        private static Part[] CollectParts(BuildingCutawayDecision buildings, RoomCutawayDecision rooms)
        {
            var roots = new Transform[buildings.PartCount + rooms.PartCount];
            var parents = new int[roots.Length];
            for (var index = 0; index < buildings.PartCount; index++)
            {
                roots[index] = buildings.PartRoot(index);
                parents[index] = buildings.ParentOf(index);
            }

            for (var index = 0; index < rooms.PartCount; index++)
            {
                roots[buildings.PartCount + index] = rooms.PartRoot(index);
                parents[buildings.PartCount + index] = -1;
            }

            var partOfRoot = new Dictionary<Transform, int>();
            for (var index = 0; index < roots.Length; index++)
            {
                var root = roots[index];
                if (root != null && !partOfRoot.ContainsKey(root))
                {
                    partOfRoot.Add(root, index);
                }
            }

            var collected = new Part[roots.Length];
            for (var index = 0; index < collected.Length; index++)
            {
                var root = roots[index];
                var renderers = new List<Renderer>();
                var colliders = new List<Collider>();
                var boxes = new List<CutawayBox>();
                var lights = new List<Light>();
                if (root != null && partOfRoot[root] == index)
                {
                    foreach (var light in root.GetComponentsInChildren<Light>(true))
                    {
                        if (OwnerOf(light.transform, partOfRoot) == index)
                        {
                            lights.Add(light);
                        }
                    }

                    foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if (OwnerOf(renderer.transform, partOfRoot) == index)
                        {
                            renderers.Add(renderer);
                        }
                    }

                    foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                    {
                        if (!collider.enabled || OwnerOf(collider.transform, partOfRoot) != index)
                        {
                            continue;
                        }

                        colliders.Add(collider);
                        if (!collider.isTrigger)
                        {
                            boxes.Add(CutawayBox.FromCollider(collider));
                        }
                    }
                }

                collected[index] = new Part(
                    root,
                    parents[index],
                    renderers.ToArray(),
                    colliders.ToArray(),
                    boxes.ToArray(),
                    lights.ToArray());
            }

            return collected;
        }

        // The innermost part whose root the transform is or lies below, or -1.
        private static int OwnerOf(Transform transform, Dictionary<Transform, int> partOfRoot)
        {
            for (var current = transform; current != null; current = current.parent)
            {
                if (partOfRoot.TryGetValue(current, out var part))
                {
                    return part;
                }
            }

            return -1;
        }

        private sealed class Part
        {
            public Part(Transform root, int parent, Renderer[] renderers, Collider[] colliders, CutawayBox[] boxes, Light[] lights)
            {
                Root = root;
                Parent = parent;
                Renderers = renderers;
                Colliders = colliders;
                Boxes = boxes;
                Lights = lights;
                LightsSwitchedOff = new bool[lights.Length];
                Originals = new Material[renderers.Length][];
                Shadows = new ShadowCastingMode[renderers.Length];
                for (var index = 0; index < renderers.Length; index++)
                {
                    Originals[index] = renderers[index].sharedMaterials;
                    Shadows[index] = renderers[index].shadowCastingMode;
                }
            }

            public Transform Root { get; }

            // The part this one lies below, or -1, which every room part has.
            public int Parent { get; }

            public Renderer[] Renderers { get; }

            public Material[][] Originals { get; }

            public ShadowCastingMode[] Shadows { get; }

            // The materials each renderer draws with while the part fades or is hidden, or null
            // before then.
            public Material[][] Fades { get; set; }

            // The runtime copies that Fades holds, which the controller owns.
            public List<Material> FadeMaterials { get; } = new List<Material>();

            public Collider[] Colliders { get; }

            public CutawayBox[] Boxes { get; }

            public Light[] Lights { get; }

            // Which lights the part switched off when it became hidden.
            public bool[] LightsSwitchedOff { get; }

            public bool Hidden { get; set; }

            // Whether the part's colliders are off, which follows the decision's passable flag.
            public bool Passable { get; set; }

            public float Visibility { get; set; } = 1f;

            public PartLook Look { get; set; } = PartLook.Visible;
        }
    }
}
