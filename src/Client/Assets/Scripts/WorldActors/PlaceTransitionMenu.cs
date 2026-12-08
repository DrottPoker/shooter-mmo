using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Text;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.WorldActors
{
    // The world menu's options for the opening of a transition end, such as a ladder or a stair:
    // going through comes first, so a left click on the opening walks the character into it, and
    // Examine describes it. The opening of an arrival-only end, which leads nowhere, offers only
    // Examine. The pointer picker knows only server actors and players, so
    // the opening is found through the ground under the pointer, in the authored click area of an
    // end. Going through only walks: the worker moves the character once it stands in the end's
    // volume, and the menu sends nothing. It offers nothing while the place cover shows; a dead
    // character's menu is blocked by combat.
    [DisallowMultipleComponent]
    public sealed class PlaceTransitionMenu : MonoBehaviour, IWorldMenuProvider
    {
        // A ground point this far outside an opening's click area, such as one exactly on its
        // face, still finds it.
        public const float AreaTolerance = 0.05f;

        // The ground under the middle of an end's volume may lie this far below its bottom.
        private const float GroundBelowVolume = 0.5f;

        private const int GoThroughAction = 1;
        private const int ExamineAction = 2;

        private WorldPlacesAuthoring places;
        private PlaceTransitionPresenter presenter;
        private WorldMenuController menu;
        private LocalPlayerSource localPlayers;
        private GameMessageLog messages;
        private TextCatalog texts = TextCatalog.Empty(TextTableFormat.SourceLocale);

        // Called by the composition root before the component is activated. The places may be null
        // for a scene without them.
        public void Initialize(
            WorldPlacesAuthoring worldPlaces,
            PlaceTransitionPresenter placePresenter,
            WorldMenuController worldMenu,
            LocalPlayerSource localPlayerSource,
            GameMessageLog gameMessages,
            TextCatalog uiTexts)
        {
            places = worldPlaces;
            presenter = placePresenter;
            menu = worldMenu;
            localPlayers = localPlayerSource;
            messages = gameMessages;
            texts = uiTexts ?? TextCatalog.Empty(TextTableFormat.SourceLocale);
        }

        // The option text for going through an opening of the kind.
        public static string OptionText(TransitionOpeningKind kind, TextCatalog texts)
        {
            switch (kind)
            {
                case TransitionOpeningKind.StairsUp:
                    return texts.Get("ui/transitions/stairs-up");
                case TransitionOpeningKind.StairsDown:
                    return texts.Get("ui/transitions/stairs-down");
                case TransitionOpeningKind.PassageEntrance:
                    return texts.Get("ui/transitions/passage-entrance");
                case TransitionOpeningKind.PassageExit:
                    return texts.Get("ui/transitions/passage-exit");
                case TransitionOpeningKind.LadderUp:
                    return texts.Get("ui/transitions/ladder-up");
                case TransitionOpeningKind.LadderDown:
                    return texts.Get("ui/transitions/ladder-down");
                case TransitionOpeningKind.PitDown:
                    return texts.Get("ui/transitions/pit-down");
                case TransitionOpeningKind.ClosedHatch:
                    return texts.Get("ui/transitions/closed-hatch");
                case TransitionOpeningKind.BoardedMouth:
                    return texts.Get("ui/transitions/boarded-mouth");
                default:
                    return string.Empty;
            }
        }

        // What Examine says about an opening of the kind.
        public static string ExamineText(TransitionOpeningKind kind, TextCatalog texts)
        {
            switch (kind)
            {
                case TransitionOpeningKind.StairsUp:
                    return texts.Get("ui/transitions/stairs-up-examine");
                case TransitionOpeningKind.StairsDown:
                    return texts.Get("ui/transitions/stairs-down-examine");
                case TransitionOpeningKind.PassageEntrance:
                    return texts.Get("ui/transitions/passage-entrance-examine");
                case TransitionOpeningKind.PassageExit:
                    return texts.Get("ui/transitions/passage-exit-examine");
                case TransitionOpeningKind.LadderUp:
                    return texts.Get("ui/transitions/ladder-up-examine");
                case TransitionOpeningKind.LadderDown:
                    return texts.Get("ui/transitions/ladder-down-examine");
                case TransitionOpeningKind.PitDown:
                    return texts.Get("ui/transitions/pit-down-examine");
                case TransitionOpeningKind.ClosedHatch:
                    return texts.Get("ui/transitions/closed-hatch-examine");
                case TransitionOpeningKind.BoardedMouth:
                    return texts.Get("ui/transitions/boarded-mouth-examine");
                default:
                    return string.Empty;
            }
        }

        // The transition end whose opening a ground point lies on: inside the end's click area,
        // its faces included, with AreaTolerance. An end without an opening, which only an
        // arrival-only end may be, is never found.
        public static bool TryFindOpening(WorldPlacesAuthoring places, Vector3 point, out int transition, out int end)
        {
            transition = -1;
            end = -1;
            if (places == null)
            {
                return false;
            }

            for (var index = 0; index < places.TransitionCount; index++)
            {
                for (var side = 0; side < WorldPlaces.TransitionEndCount; side++)
                {
                    if (places.OpeningKind(index, side) == TransitionOpeningKind.None)
                    {
                        continue;
                    }

                    var area = places.OpeningArea(index, side);
                    var minimum = area.min;
                    var maximum = area.max;
                    if (point.x >= minimum.x - AreaTolerance
                        && point.x <= maximum.x + AreaTolerance
                        && point.y >= minimum.y - AreaTolerance
                        && point.y <= maximum.y + AreaTolerance
                        && point.z >= minimum.z - AreaTolerance
                        && point.z <= maximum.z + AreaTolerance)
                    {
                        transition = index;
                        end = side;
                        return true;
                    }
                }
            }

            return false;
        }

        public void AddWorldMenuOptions(WorldMenuBuilder worldMenu)
        {
            var player = localPlayers != null ? localPlayers.Controller : null;
            if (player != null && player.TryFindGroundPoint(worldMenu.Ray, out var point))
            {
                AddOptionsAt(worldMenu, point);
            }
        }

        // The options for the ground point under the pointer, which AddWorldMenuOptions found.
        public void AddOptionsAt(WorldMenuBuilder worldMenu, Vector3 point)
        {
            if (IsCovered() || !TryFindOpening(places, point, out var transition, out var end))
            {
                return;
            }

            var kind = places.OpeningKind(transition, end);
            var verb = OptionText(kind, texts);
            if (verb.Length == 0)
            {
                return;
            }

            // The opening of an arrival-only end leads nowhere, so it is only examined.
            if (places.CanBeEntered(transition, end))
            {
                worldMenu.Add(WorldMenuOption.ForGround(this, GoThroughAction, verb, worldMenu.Ray, true));
            }

            worldMenu.Add(WorldMenuOption.ForExamine(
                this,
                ExamineAction,
                -1,
                default(WorldPointerCandidate),
                texts.Get("ui/world/examine"),
                string.Empty,
                WorldMenuTargetStyle.None,
                ExamineText(kind, texts)));
        }

        public bool ExecuteWorldMenuOption(WorldMenuOption option)
        {
            if (IsCovered())
            {
                return false;
            }

            switch (option.Action)
            {
                case GoThroughAction:
                    return GoThrough(option.Ray);
                case ExamineAction:
                    if (messages == null || option.Argument.Length == 0)
                    {
                        return false;
                    }

                    messages.Add(option.Argument, Time.unscaledTime);
                    return true;
                default:
                    return false;
            }
        }

        // Walks to the ground under the middle of the opening's volume. The option may be old, so
        // the opening is found again under its ray; an arrival-only end has no volume to walk to.
        private bool GoThrough(Ray ray)
        {
            var player = localPlayers != null ? localPlayers.Controller : null;
            if (player == null
                || !player.TryFindGroundPoint(ray, out var point)
                || !TryFindOpening(places, point, out var transition, out var end)
                || !places.CanBeEntered(transition, end))
            {
                return false;
            }

            var volume = places.Volume(transition, end);
            var middle = new Vector3(
                (volume.minimumX + volume.maximumX) * 0.5f,
                volume.maximumY,
                (volume.minimumZ + volume.maximumZ) * 0.5f);
            var down = new Ray(middle, Vector3.down);
            if (!player.TryFindGroundPoint(down, out var ground)
                || ground.y < volume.minimumY - GroundBelowVolume
                || ground.y > volume.maximumY)
            {
                return false;
            }

            return player.MoveTo(ground) != 0;
        }

        private bool IsCovered()
        {
            return presenter != null && presenter.IsCovered;
        }

        private void OnEnable()
        {
            if (menu != null)
            {
                menu.AddProvider(this, WorldMenuOrder.WorldInteraction);
            }
        }

        private void OnDisable()
        {
            if (menu != null)
            {
                menu.RemoveProvider(this);
            }
        }
    }
}
