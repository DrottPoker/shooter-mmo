# Game Features

Start with [controls](#controls), [character selection](#character-selection)
or [joining and leaving a Shard](#shard-entry-and-exit).

- Explore the [World](#worlds), [buildings](#buildings) and
  [underground places](#moving-between-places).
- Manage [inventory](#player-inventory-foundation), [loot](#corpses-and-looting),
  [trade](#currency-and-vendor-trade), [gathering](#gathering) and [quests](#quests).
- Use [chat](#shard-chat), the [Social window](#social-window) and [parties](#parties).
- Learn [combat](#combat), [abilities](#abilities-and-casting),
  [potions](#potions-and-the-action-bar) and [leveling](#level-and-experience).
  See [Mobs](#mobs-in-the-development-worlds) for enemies and drops.

See [Manual Testing](MANUAL_TESTING.md) to try a feature,
[Unity Client Architecture](UNITY_CLIENT_ARCHITECTURE.md) for implementation
and [Service Features](SERVICE_FEATURES.md) for server behavior.

## Content Updates

Enter World checks the current game content. If items, quests, abilities or
texts changed, the character screen shows `Checking for updated game content...`
and continues after the update. A release with new graphics, sound or maps
also shows download progress in MB. Keep the game open. If a reconnect
finds updated content, select Enter World from character select. If the update
fails, try again. Install a new build when the game requests a client update.

## Controls

| Input | Does |
| --- | --- |
| Left click | Runs the top option of the [World Menu](#world-menu) at once: walk, attack, select, talk, gather, or loot |
| Left button, held after a click that walked | Steers the walk toward the ground under the pointer, see [Player Movement](#player-movement) |
| Right click | Opens the world menu with every option for what is under the pointer |
| Middle mouse button, dragged | Turns and tilts the camera |
| Arrow keys | Left and right turn the camera, up and down tilt it |
| Scroll wheel | Zooms the camera |
| `Escape` | Closes one thing per press, starting with a question, a focused text field, the world menu, a pointer action, then the newest window, menu, or panel. With no interface open it releases the [target](#combat), ends the attack and cancels an interaction or approach. With nothing to clear it opens the game menu. |
| `Tab` | Makes the next hostile in front of the camera the [target](#combat) |
| `B` or `I` | Opens or closes the Inventory window |
| `C` | Opens or closes the Equipment window |
| `L` | Opens or closes the [quest log](#quests) |
| `K` | Opens or closes the [Abilities window](#ability-bar) |
| `Enter` in the World | Opens [chat](#shard-chat) or sends the current message |
| `O` | Opens or closes the [Social window](#social-window) on Character Select and in the World |
| `1` to `9`, `0` | Uses the slot of the [ability bar](#ability-bar) |
| `Shift`+`1` to `9`, `0` | Uses the slot of the [action bar](#potions-and-the-action-bar) |
| `Shift`, held while dragging a stack | Drags half of the stack |
| `Shift`, held while right-clicking a stack | Sends half of the stack where a right-click sends it |
| `Ctrl`, held while clicking a stack | Asks how many items to take and carries them on the pointer |
| `F2` | Opens or closes the [Debug Menu](#debug-menu-f2) |
| `F3` | Opens or closes the [Admin Menu](#admin-menu-f3), whose tools work in the Development environment; a release build has no Admin menu |

Clicks and scrolling over a panel never reach the world. A click on a window,
menu, or panel brings it to the front, so it draws over the others of its kind
and the next `Escape` closes it first. While you type in a text field, such as
the inventory search, `B`, `I`, `C`, `L`, `K`, `Tab`, `F2`, and `F3` are text and
do nothing, and `Escape` only leaves the field. The cursor always stays visible and
free. There is no keyboard movement, sprint, jump, or aim. Gamepad
bindings and player-configurable rebinding are not implemented.

The game menu keeps the World running and takes the pointer and keyboard.
`Escape` or the close button closes it. `Settings` opens five categories,
`Game`, `Interface`, `Graphics`, `Keybindings` and `Sound`. Only `Graphics`
has controls. `Back`, the close button or `Escape` returns to the game menu
and discards unapplied changes.
`Logout` returns to CharacterSelect with the account still signed in.
`Exit Game` closes the client or stops Play Mode in the Editor.

### Graphics

- Use the arrows to change screen mode (Windowed, Borderless or Fullscreen)
  and resolution in the Windows player. In the Editor, the Game view controls
  both. VSync takes precedence over the FPS limit. Turning it off restores
  the last limit, including Unlimited.
- Low, Medium and High set render scale, texture quality, shadows and MSAA
  together. Change any of them independently and the preset reads Custom
  until the values match a preset again. Defaults selects High, turns off
  VSync, removes the frame cap and retains the original display.
- Apply saves the settings locally for all characters on this client. When
  the display changes, confirm with Keep changes within 15 seconds. Revert,
  Escape, closing the question or letting time run out restores the previous
  display and discards the whole edit.

## Account Entry Flow

- LoginMenu and CharacterSelect share a landscape and a dark Skiffer frame.
  LoginMenu underlines the active tab and the focused field. `Log In`
  takes an email or a username and a password; `Create Account` takes an email,
  a username, and a password, with the rules of each below its field, and logs
  the new account in. The DirectoryService address and the request and realtime
  timeouts show at the bottom of the screen, and above them the environment the
  client was built for and which build it is: the Unity Editor, or a
  development or release build with its commit, its build time, and the
  protocol version and simulation revision of its code, which say which servers
  it can play on. When the
  DirectoryService address was overridden at start, a warning line says so.
- `Log In` starts with the last login name used on this computer and puts the
  caret in the password. In the Editor and in development builds, the fields
  start with the local development account `player_one` and its password.
- `Tab` and `Shift+Tab` move between the fields, and `Enter` sends the open
  tab. A successful request loads CharacterSelect. While a request runs, the
  form is disabled, so a second click or `Enter` cannot send it again. A failed
  request shows its reason in red under the button, with its stable error
  code; when DirectoryService does not answer, the message names its address.
- When too many players log in or create accounts at once, a login waits for
  up to 10 seconds. When DirectoryService is too busy even for that, the card says
  `The game service is busy.` with a countdown, and the client tries again by
  itself, up to five times. `Esc`, a change to the form, or the other tab
  stops it; when every try was busy, the card says
  `The game service is busy. Try again in a moment.`
- Only one client session may be active for an account. A login on a second
  client replaces the first one: the first client is disconnected from its
  shard, clears its local account state, and returns to LoginMenu, whose card
  says `This account logged in from another client.`
- A login lasts 14 days after the client was last used and 90 days at most, and
  never ends while the character is in the World, also past those days: it
  ends once the character left the World.
- When the account session expires or is revoked, the client returns to
  LoginMenu within a few seconds, also outside a World, and the card says why,
  such as `Your login has expired. Log in again.`

## Character Selection

CharacterSelect has a top bar with the signed-in account, `Refresh`, and
`Log Out`. Its two columns mark the selected rows with an amber edge. The
left column lists the account's characters, each with its level, body
model, and gold, such as `Level 12  ·  Human Male  ·  100 gold`. The right
column shows the shards and confirms the chosen character and destination
above `Enter World`. During creation it shows the name and appearance options
instead. For a first character, the form opens without a roster. A status
line at the bottom shows the result of the last action.

The figure beside the panel wears the selected character's saved equipment,
including the current hood position. Drag the figure horizontally to turn it.
During creation, each body and look choice updates the figure before you save.
Cancel restores the selected character. Refresh reads the latest saved look.

- A click chooses a character or an online shard; an offline shard cannot be
  chosen. Each shard shows its region, fleet, and `Online <players> /
  <capacity>` or `Offline`.
- `Enter World`, `Enter`, or a double click on the chosen character or shard
  enters the World of the chosen shard with the chosen character, as
  [Shard Entry And Exit](#shard-entry-and-exit) describes. Without a character
  or an online shard, a line above the button says what is missing.
- CharacterSelect starts with the character and shard of the last `Enter World`
  on this computer; otherwise it chooses the first character and the first
  online shard.
- `New Character` opens the creation, and an account without characters starts
  there. Creating a character takes its name, its body model, `Human Male` or
  `Human Female`, and its look with rows that step through the choices with `<`
  and `>`: face, eyes, scar, tattoo, underwear per body slot, and hair. A
  required choice starts at its first option, and scar, tattoo, and hair start
  at `None`, so a character may be bald. `Create Character` or `Enter` creates
  it and chooses it; `Cancel` returns to the chosen character.
- `Refresh` reloads the characters and the shards and keeps what is chosen.
  `Log Out` logs the account out and returns to LoginMenu.
- While an action runs, every control is disabled.

The body model and the look are stored with the character, and every client
shows them. The level is the one GameService stored when the list was read.
Changing the look in the game, such as at a barber, deleting a character, and statistics
are not implemented.

## Shard Entry And Exit

- Enter World opens a loading screen with the Shard name. It checks for
  updates, downloads missing content, checks versions and connects to the
  Shard. The bar shows bytes transferred during downloads and moves back and
  forth while waiting. The screen stays up until the first World view is ready.
- A failed update or a refused join returns control to CharacterSelect with
  the reason. If the World fails to load after the worker accepts the character,
  the client leaves the Shard.
- If the game and Shard are incompatible, [the version message](#version-messages)
  explains whether to update the game or wait for the Shard.
- `Logout` in the game menu and `Leave Shard` in the Debug menu both wait for
  the worker to confirm the leave before returning to CharacterSelect. During
  a reconnect they return at once.
- When a worker shuts down, the game keeps you signed in at CharacterSelect.
  Wait for the shard to return, press Refresh, choose a shard and press Enter
  World. A replacement worker requires a new choice even if the shutdown
  notice never arrived.
- When the network connection drops, the World stays on screen. After
  10 seconds without contact, a notice in the upper middle of the screen
  says `CONNECTION LOST` and `Trying to reconnect to the world... <n> s left.`
  The countdown starts at 50. The game tries to join the same worker with
  the same character, with a short pause between attempts. The character
  stands where it was, a click does not move it, and nothing is sent; the
  camera still turns. Other players, NPCs, and Mobs leave the screen and come
  back with the join. When the join succeeds, the notice goes and the
  character goes on where the shard says it stands, with its health and mana:
  its body, if it was still there, or a new entity at the place it was saved.
- If the connection is still down 60 seconds after the last contact, the
  client returns to CharacterSelect with `Lost connection to the world.
  Select a shard to try again.` A final refusal ends the countdown early.
  A version mismatch shows the reason for the refusal.
- Every other end of a World returns to CharacterSelect with its reason above
  the selection frame, such as `This character connected from another client.`, `The
  character is no longer in the world.`, or `The connection sent too much at
  once and was closed.`; without an account session, or after a login on
  another client, it returns to LoginMenu with the reason on the card. A shard
  that shuts down says `The shard shut down. Try joining again in a moment.`
- If the game service stops answering, the character can still walk and fight.
  A short interruption passes without a warning if you take no action that
  requires saving. Trying to move or use items, loot, trade, buy insurance,
  update a quest, gather or change your look can then show `The server can't
  save that change right now. Please try again in a moment.` The message
  clears from the window when the game service is back. The game then
  saves pending deaths, quest kills, Mob corpses and spent arrows.
  If the outage lasts two minutes, the shard closes and the client returns
  to LoginMenu. Sign in again when the service is back.
  The character enters again where it was last saved, at most
  30 seconds before. A death that could
  never be saved ends the connection with `Your death could not be saved. Your
  character continues as it was last saved.`
- After a leave or a lost connection the character's body stays in the world
  for 20 seconds, and longer while it is attacked: others see it standing,
  Mobs and players can attack and kill it, and entering the same character
  again in time takes it over where it stands, with its health and mana. After
  `Logout` or `Leave Shard`, CharacterSelect counts down on that character's page: `This
  character is still in the world for about <n> more seconds. Enter World
  takes over its body where it stands.`, and on any other character's page
  `<name> is still in the world for about <n> more seconds. Another character
  can enter once it is gone.` The count is the least the body stays, since a
  hit extends it on the shard, so the text goes at zero and `Enter World`
  stays usable throughout. While the body stands, entering another character
  of the account shows `Another character on this account is still in the
  world.` with the hint to try again in a moment. The rules are in
  [The Body That Stays](GAME_DESIGN.md#the-body-that-stays).
- A character enters where it left the World, facing the same way, with the
  health and mana it had, after a leave, a logout, a disconnect, or a worker
  restart. In another World, or after that World's collision changed, it enters
  at the World spawn but keeps its health and mana. A new character enters at
  the World spawn with full health and mana.

### Version Messages

A refusal during entry or reconnect returns you to CharacterSelect. For
[server checks and error codes](SERVICE_FEATURES.md#versions-of-a-join),
see Service Features.

| Cause | Message |
| --- | --- |
| The Shard no longer supports your game version | `Your game is out of date. Update it to play.` |
| The Shard is older than your game | `This shard has not been updated to your version of the game yet. Try again in a few minutes.` |
| Different simulation | `Your game and this shard are on different versions. Update the game, or try again in a few minutes if it is up to date.` |
| Different World collision data | `The world data of your game does not match this shard. Update the game, or try again in a few minutes if it is up to date.` |
| The Shard switched Worlds since selection | `This shard has changed worlds. Refresh the shard list and try again.` |

## Worlds

The game has two development Worlds, both readable greyboxes with a meter grid
on the ground, signs that name every zone and test station, and floor labels
with the measured values. Development World 2, the test World, is 384 by 384
meters with a walled town in the center and a test zone in each direction, and
Development World 1, the stress arena, is a 64 by 64 meter walled floor that
keeps every player, bot, and actor within one interest radius, so everyone sees
everyone. Their layouts are in [Development Worlds](DEVELOPMENT_WORLDS.md).

Other players, NPCs, Mobs, and resource nodes appear when they come within
128 m and disappear when they move beyond 144 m. Other characters move smoothly,
at an even speed; after a network stall the delay recovers instead of growing:

- Within about 50 m they move with every snapshot, 15 times a second, about
  133 ms behind the server.
- Farther away their positions come about five times a second, and they move
  as smoothly about 0.4 s behind. Crossing from one distance to the other
  slows or speeds a character up by at most an eighth for about a second.
- A character that stops stands where it stopped. One whose updates pause
  walks on for a quarter of a second, slows to a stop over the next quarter,
  and returns to its true place without a jump.
- In a dense crowd the nearest stay at the full rate and the farther ones are
  updated less often, the farthest about once a second.
- Fights show in full within about 70 m: every attack, arrow, bolt, damage
  number, and health change. Beyond that a fight shows only its outcome: a
  character's look and health catch up within a second, without the attacks
  that led there, and a death, a respawn, a Mob that gives up the fight, and a
  resource node that is used up or returns show at once. One's own target and
  whoever attacks one's character show in full at any distance.

Interest is described in
[Interest Management](SERVICE_FEATURES.md#interest-management), what is sent
when in
[Entity Registry And Replication](SERVICE_FEATURES.md#entity-registry-and-replication),
and what a far viewer receives in [Detail Radius](SERVICE_FEATURES.md#detail-radius).

## Day And Night

The surface has a shared 75-minute day. Dawn lasts ten real minutes, daylight
forty, dusk ten and night fifteen. The sun rises in the east and sets in the
west. A few broad cloud banks drift together with clear sky between them.
They keep their shape and slow pace even during a time preview. The distant
haze, water and shadows change with the sky. Stars appear at dusk. The moon
travels low across the northern sky, with enough cool light in shade to see
the ground between the warm pools of light around lamps.

Lower the [orbit camera](#orbit-camera) to see the horizon. Underground
places keep their own light while time passes outside. The cycle changes
only the view, with no change to simulation or visibility rules.
The [Admin menu](#admin-menu-f3) lets a developer preview any time of day.

## Characters And Their Looks

- Every player shows a human body, male or female, in the look stored with its
  character: face, eyes, paint layers such as a scar, a tattoo, or underwear,
  and hair. The body stands, walks, and jogs with the speed it moves at, and
  its eyes blink now and then while it is seen up close.
- Every player wears the garments of the items it has equipped, such as a linen
  shirt, a wool robe, or a wool hood, and holds its weapon and shield. The
  local player changes as soon as it equips an item, and others as the worker
  sends their equipment. Robes swing with the body.
- No item can be worn as a cloak: cloaks will be achievement rewards worn from
  a window of their own, as
  [Game Design](GAME_DESIGN.md#achievements-and-cloaks) describes. The Wool
  Cloak, Blue Wool Cloak, and Red Wool Cloak stay as items that cannot be
  equipped, no vendor sells them, and the cloak garment shows only in the
  Unity Editor's [Wardrobe](ART_PIPELINE.md#the-wardrobe).
- A gathering tool shows only while its character gathers; see
  [Gathering](#gathering).
- A worn hood can be lowered and raised with the `Lower <item>` or
  `Raise <item>` button in the inventory footer, and every client shows it.
- A dying body closes its eyes and keeps its clothes until its character
  respawns. A player corpse then shows the dead character's body with closed
  eyes, its look, and the garments still in it, and an item looted from it,
  such as the robe, leaves the lying body at once.
- Development bots show either body with a varied look, outfit, and weapons
  chosen by their ids.
- In the Development environment, the Admin menu's Look tab changes the stored
  body model and look; see [Admin Menu (F3)](#admin-menu-f3).
- The Debug menu setting `Tint bodies: you purple, players orange, bots blue`,
  off by default, tints the local player purple, other players orange, and
  development bots blue.

How the bodies and garments are put together is in
[Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md).

## World Menu

Every world action goes through one menu, as in RuneScape:

- A right click opens a menu with every option for what is under the pointer,
  headed `Choose Option` and ending with `Cancel`. A left click runs the top
  option at once, without opening the menu.
- The menu lists every target under the pointer, up to 100 m from the camera,
  nearest first, and never targets hidden behind solid geometry. Each target's
  actions come first, then `Walk here`, then `Examine` for each target. A wolf in
  front of an Iron Vein gives `Attack Frostwolf`, `Mine Iron Vein`, `Walk here`,
  `Examine Frostwolf`, `Examine Iron Vein`, and `Cancel`.
- An NPC or resource node offers one option per capability, in the order its
  content lists them, with the verb from the content, such as `Quests`,
  `Talk-to`, `Trade`, `Bank`, `Recover`, `Insure`, and `Craft` for Mira the
  Quartermaster, `Mine` for an Iron Vein, or `Chop down` for an Oak Tree. The
  first is the left-click action. Choosing one walks into range, opens the
  interaction, and starts that service: `Quests` opens the
  [quest dialog](#quests), `Trade` the vendor, `Bank` the Character Bank,
  `Recover` Recovery Storage, and `Mine` starts mining. `Talk-to` and `Insure`
  open the interaction panel, where their choices are. When the interaction is
  already open, the service starts without walking.
- A living Mob offers `Attack`, and so does another character when the Shard
  allows player versus player and the two are outside a common party.
  Another character that cannot be attacked, and
  a Mob walking home after a fight, offer `Select` instead, which makes it the
  [target](#combat) without attacking it.
- A corpse offers `Loot Corpse of <name>`, but the corpse of a Mob that another
  player tagged offers only `Examine`.
- `Walk here` is always offered and walks to the ground under the pointer.
- `Examine` shows the target's short description from the actor content in the
  message area in the bottom left corner, such as "Ice crystals rise from its white
  ruff. Its pale blue eyes follow your every move." A corpse shows "The remains
  of <name>." The area shows the
  newest five messages, and each fades out after 12 seconds. A target the player
  cannot reach also leaves a message there.
- Target names are colored by kind: NPCs and Mobs yellow, objects such as
  resource nodes cyan, corpses orange, and other characters white.
- Next to the pointer, the left-click option is shown with the number of other
  options, such as `Attack Frostwolf / 3 more options`. Bare ground shows
  nothing.
- The menu closes when an option or `Cancel` is chosen, on a click elsewhere in
  the world, on `Escape`, or when the pointer moves a short distance away from
  it. An `Escape` that closes the menu does nothing else: the attack, the open
  interaction, and the inventory stay as they are.
- Options run against the world as it is when they are chosen, so an option for
  a target that left or died in the meantime does nothing and ends nothing else,
  such as an attack.
- While the character is dead the menu offers nothing.
- Every option except `Examine`, `Invite to party`, `Attack`, and `Select` ends
  an attack, as walking away does, and keeps the [target](#combat).

Capability availability is not known before an interaction opens, so the menu
lists every capability, and a capability that is not available says so in the
interaction panel. SimulationWorker still validates range, line of sight,
revision, session, and availability for every request.

## Player Movement

- Left-click the ground, or choose `Walk here`, to walk there. The client plans
  a route around walls, buildings, and cover on a fine internal grid that the
  player never sees, and the character starts walking on the next simulation
  tick.
- A click on a spot that cannot be reached, such as a wall face or a roof, walks
  to the closest reachable point on open ground. A point under a roof, bridge,
  or mountain that is lower than the click, such as a tunnel floor right below a
  clicked mountainside, is used only when no open point is reachable. A click
  more than 64 meters away walks toward it as far as the search reaches.
- A new click replaces the current route at once, and the previous route
  continues until the new one is planned, so a long search never stalls a frame.
- Holding the left button down after a click that walked steers the walk: the
  destination follows the ground under the pointer, with a new route up to ten
  times a second once the point moved 0.25 m or more, so holding the button with
  the pointer ahead of the character keeps it walking. Hovering a target or a
  panel while holding changes nothing, and a pointer that meets no ground keeps
  the current route. Releasing the button lets the character walk on to the
  last destination. A left click on a target and an option chosen from the menu
  never steer, and a right click or death ends the steering.
- The character walks at one speed, 5 meters per second, slowed by a heavy load
  as [Carry Weight And Encumbrance](#carry-weight-and-encumbrance) describes, and
  turns toward its direction of travel. It climbs steps up to 0.35 m and slopes
  up to 45 degrees; steeper surfaces are not ground. Stairs and ramps are walked
  at the same speed up and down. Routes never step off a
  ledge higher than 0.4 m, so from a raised platform they take the stairs down; a
  character that leaves the ground falls and keeps its momentum until it lands.
- Characters wade in water and never swim. Below 0.5 m of water at the feet
  they walk at full speed; from 0.5 m deep they wade at 60 % of their speed,
  on top of any slowdown from a heavy load. Water deeper than 1.2 m stops them
  at its edge like a wall, so a click into deep water walks to the nearest
  reachable point, and routes go around deep water, over a bridge, or through a
  ford. A route walks around wading water when that is faster than wading
  through it. A character that falls into deep water walks out of it. Water
  stops neither sight nor arrows, and Mobs follow the same rules, on the
  surface and in an underground room alike.
- Water is stylized and clear: light where it is shallow, with the ground and
  light patterns showing through, and deep blue further out, with foam along the
  shores, around everything that stands in it, in lines that roll onto the
  beach, and where a river runs fast over a ford. Rivers flow downstream, the
  sea moves in gentle waves out to the horizon, and a waterfall falls from rock
  into a pool that can be waded under it, with the pool's water showing through
  the falling water. Each zone can give its water other colors, such as a dark
  mountain lake. The water moves the same however long the game runs.
- Players and Mobs that stand in water leave rings that spread on the surface,
  often while they move, and splash droplets up around their legs as they wade.
  On the sea the rings ride up and down on the waves.
- A route that collision blocks for half a second ends, so the character never
  keeps pushing against a wall.
- A small yellow disc marks the destination until the character arrives.
- The character moves smoothly at the frame rate, not in steps of the 30 Hz
  simulation, and small corrections from the server are smoothed. The worker
  moves the character one step per input like the client, so uneven packet timing
  does not pull it back and forth. A route continues for about 100 ms when inputs
  arrive late; after a longer gap the character waits until the inputs arrive and
  then catches up.
- Steps and short drops on flat ground are smoothed over 100 ms; ramps, falls,
  teleports, and large corrections are not.

SimulationWorker owns the position, collision, and route progress; see
[Server-Authoritative Movement](SERVICE_FEATURES.md#server-authoritative-movement).
The movement course and the highlands of Development World 2 show every limit,
as [Development Worlds](DEVELOPMENT_WORLDS.md#movement-course) describes. In the
highlands the player walks over hills, up a mountain's walkable face, and
through a tunnel below it, and is stopped by cliffs steeper than 45 degrees,
which rock paint marks. Moving platforms, dynamic doors, and physics objects are
not implemented, and running with run energy is planned in
[Movement And Camera](GAME_DESIGN.md#movement-and-camera).

## Orbit Camera

- The camera orbits the player from behind and above. Drag with the middle mouse
  button to turn and tilt it, or hold the arrow keys: left and right turn it, up
  and down tilt it. While a text field has the focus the arrow keys move its
  caret instead.
- The scroll wheel zooms between 0.6 and 10 meters from the pivot at neck height,
  15 percent per notch, and the zoom eases in. Fully zoomed in, the camera stays
  about 30 centimeters from the character.
- Tilt is limited to 10 through 80 degrees above the horizon. The camera starts
  6 meters away and 40 degrees above the horizon, behind the player.
- World barriers pull the camera in front of them at once, and it eases back
  out after the obstruction clears: the ground and terrain, mountains and big
  rock, walls, buildings, stairs, platforms, and bridges. Outdoors the camera
  passes small single things, such as props, tree trunks, boulders, sign posts,
  cover blocks, crates, and corpses, so they may stand between the camera and
  the character, where the character's silhouette shows. Underground the camera
  passes everything. The camera never collides with its own character. A
  building that opens, because the character is inside it or near it or
  because it stands in the camera's way, does not pull it in with its hidden
  roof, storeys, and cut walls, or with a storey that shows early on a stair,
  as [Buildings](#buildings) describes.
- Only the walls and roofs of buildings and underground rooms open. Where
  anything else hides the player's own character, such as a tree, a cliff, a
  prop, a pillar, a bridge, a rail, or a timber frame, or another character, a
  dark, half-transparent silhouette of the character shows on it, in the
  character's shape with its garments, hair, and held items, and with the holes
  of a garment such as a net shirt. It shows on the surface, in buildings, and
  underground. No silhouette shows where the character is visible, and none on
  the character itself, such as an arm behind its own body. Other players,
  NPCs, and Mobs have none.
- Scrolling over a panel does not zoom.

## Buildings

A building that opens shows its inside while the player's character stands in
it or near it, and while it stands between the camera and the character, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides.
In Development World 2 the test house east of the spawn has two storeys, the
open house and the arcade open their roofs, and the pilot keep in the northwest,
the first building modeled in Blender, has a ground floor, an upper floor, and a
tower with a top room, lit by a torch at its gate, a lantern in its hall, and
glowing candles on each floor; see [Town](DEVELOPMENT_WORLDS.md#town).

- When the character comes within 3 m of a building, seen from above, the roof
  and every storey above the one it stands on fade away in 0.2 seconds, so the
  player sees in before the character walks through the door. The building
  stays open until the character is more than 4 m away, so a character at the
  edge does not flip it. The storeys below stay. A character that walks along a
  street opens the buildings it passes. What counts is the outline of the
  storeys above the character's own: on the roof of a lower wing the building
  opens only near a part that rises above that roof, such as a tower, and a
  character below the lowest floor or on the top roof does not open it.
- The character is inside wherever some part of the building is over its head,
  whatever the building's shape: on the roof of a lower wing, in a courtyard,
  or in the corner beside a tower it is outside. What opens follows the floor
  the character stands on, so turning the camera inside changes nothing about
  it, except on a stair, where the storey above may show or hide as the next
  point describes.
- On the way up a stair, once the feet are within 1.5 m of the floor above and
  that floor is over the character, the storey above shows too, so the player
  sees where the stair leads and can click on that floor before the character
  arrives. It keeps showing down to 1.75 m below the floor, so a character at
  that height does not flip it. It shows only while it does not come between
  the camera and the character: while the line from the character's neck to the
  camera passes within 0.3 m of its floor, railing, or furniture, it stays
  hidden, so from one side of a stair it shows a step or two later than from
  another, or not until the character stands on it. Once it shows, it hides
  again only when that line comes within 0.15 m, so turning the camera at the
  edge does not flip it. The roof never shows early. On the way down the
  storey above stays open until the feet are more than one step, 0.35 m, below
  its floor, and then stays hidden all the way down; it shows early again only
  after the character has gone more than 1.75 m below that floor or stood on it
  again.
- A building outside opens the same way while it stands in the camera's way,
  that is, while the line from the character's neck to where the camera wants
  to be passes within 0.3 m of one of its parts. It hides what lies above the
  storey the character is level with, so the camera stays at its distance.
  When the character leaves a house with the camera behind it, the house stays
  open until the character is more than 4 m away and the camera's line is clear
  of it, and walking behind a house opens it. Several buildings can be open at
  once.
- Walls of the storeys that show, from the one the character stands on up, drop
  to their 0.3 m base, so each room keeps its outline. Every outer wall that
  faces the camera is cut, so the building opens toward the camera like a
  doll's house, and the outer walls on the far side stand. That holds outside
  too: a character that walks along a wall with the camera beyond the wall's
  face sees that wall cut. Any wall, inner or outer, is also cut while, seen
  from above, it lies on the line between the character and the camera.
  Turning the camera cuts the walls on its new side and brings back the
  others.
- While the character stands in a doorway, its wall is cut wherever the camera
  is, so the camera never sticks to the door frame and jumps in to the
  character. A character standing beside a wall with the camera on its own side
  does not cut it.
- The light inside stays as it was: a hidden part still casts its shadow. A
  light on a hidden part, such as a torch on a cut wall or a lamp on a hidden
  storey, goes out with it and comes back with it. A glowing part, such as a
  candle, fades with its storey.
- A hidden part takes no click. A click passes through it to the floor or to the
  target behind it, and it does not pull the camera in.
- A storey that shows early on a stair does not pull the camera in either,
  until the character stands on it, so its floor, railing, and furniture never
  bring the camera in to a character still on the stair. A click on its floor
  still walks there. Until then the pointer also picks through that storey, so
  a character, NPC, or node right below its floor under the pointer is picked
  instead of the floor.
- Other players, NPCs, Mobs, and corpses on a hidden storey are hidden with it,
  with their names, health bars, quest markers, and menu options, and they come
  back when the storey does. They disappear and come back at once, without the
  fade of the storey.
- A target that goes onto a hidden storey stays the target. The target frame
  keeps its name and health, as for a target out of view, but the character
  does not follow it there while it is hidden.
- When the character walks away, everything fades back.
- Hiding is only in the picture. Hidden roofs, walls, and floors still stop
  movement, sight, and arrows for everyone, and other players see the building
  as it is from where they stand.
- Only buildings authored to open do so. Other buildings, terrain, trees,
  cliffs, sign posts, and other things outdoors stay solid; other buildings,
  terrain, and cliffs still pull the camera in, while the camera passes trees,
  sign posts, and other small things. Where one hides the player's own
  character, its dark silhouette shows, as [Orbit Camera](#orbit-camera)
  describes.

## Moving Between Places

A World's surface and its underground rooms are separate places, joined only
by transitions, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides.
In Development World 2 a stone stair that descends through the floor of the
pilot keep's room east of its hall into the dark leads to the keep's upper
cellar, and a stair in the cellar leads back. Both cellars are rooms of painted
stone and wood. The upper cellar is a storeroom with barrels, crates, a table,
and a stool, behind a stone wall with an arched gateway whose iron gate stands
open; beyond it a stairwell in the floor leads
down to the lower cellar, a crypt with tombs, two pillars, and a raised part
with an altar, and a stair there leads back up. A timber frame in the quarry's
east rock wall is the mouth of a mine, a large natural cave whose walls of
painted rock are only 2.5 m high, so the camera sees over them, with timber sets
holding the roof along its passages: a lit passage leads to a hall with
four rock pillars, three Frostwolves, and a ledge up a ramp, and from there dark
passages climb 5 m to a sharp bend, cross a deep black chasm on a timber bridge
between stone curbs, and
lead to a shaft whose ladder climbs to open ground in the World's south-east
corner; a side drift holds five Iron Veins. In the town, a hatch with a ladder
just north of the open house leads down a shaft into a small root cellar of
the same rock: a landing, a ramp down, and a store with a pillar and an alcove,
lit by two torches. A timber frame in the store's east wall leads out only, to
a boarded mouth against the outside of the town's west wall, and a pit in the
town's south-east part leads in only, down into the store's alcove. A timber
frame at the foot of the waterside plateau's east side is the mouth of the
waterside cave, a cave of the same rock with water in it: a river that runs
from a spring pool to a lake, crossed by a ford or a timber bridge, a lake with a beach and
an island reached over a sill, and a terrace with a pond whose brook falls
into the spring pool. The water pours into the pond out of the cave's north
wall and leaves the lake through its south wall. Meadow Rift connects the
meadow mouth to a hatch farther east. Its upper path crosses a chasm and a
shallow spring. Below the waterfall, a raised bridge and a ford cross the
same river. The southern path leads to a lake and a high overlook. The
blue-green light and closer fog belong to this cave alone. The chambers
widen and narrow around outcrops. Rock ridges follow the bends in the
walls, shallow banks darken at the water and shelves of rock
mark deeper water. See
[Underground Area](DEVELOPMENT_WORLDS.md#underground-area).

- A character walks down the keep's cellar stair from its head; a stone curb
  along its open side and its far end keeps it from stepping in from the side,
  and nobody falls into the well. On the two lowest steps it stands at once on
  the cellar floor in front of the stair, and one that walks up that stair
  stands at once in the keep in front of the cellar stair's head, facing away
  from it.
- In the upper cellar the character walks through the gateway and down the
  stairwell from its north end; the curb along its other sides keeps it from
  stepping in from the side. On the three lowest steps it stands at once on the
  lower cellar's floor in front of its stair, and one that walks up that stair
  stands at once in the upper cellar beside the stairwell.
- In the lower cellar a flight of steps 6 m wide leads onto the raised part;
  beside it the part's edge is too high to climb. The barrels, crates, table,
  stool, tombs, altar, and torch stands are too high to step onto.
- A left click on any step, the sill, or a curb of the keep's cellar stair
  climbs down: the character walks down to its lowest steps. The right-click
  menu offers `Climb down the stairs` and `Examine`, which says `Stairs that
  lead down into the dark.`, and so does any visible step, curb, or black side
  of the upper cellar's stairwell. On any step of a stair up the same offers
  `Climb up the stairs` and `Stairs that lead up into the dark.`. Each walks the
  character to the end of the way through.
- In the mine the character walks the passages, which climb and fall on ramps,
  and up the ramp onto the ledge; the ledge's edge toward the hall and the rock
  walls are too high to climb. A curb of rough stones on both rims of the chasm
  beside the bridge and the bridge's rails keep everyone from walking in, and
  nobody falls in from above, so the
  chasm is crossed only on the bridge. The posts of the timber sets and the torch stands are obstacles
  that the character walks around.
- In the waterside cave the water is waded and stops the character as on the
  surface: the ford's sill and the island's sill are waded at 60 % speed, the
  brook on the terrace is ankle deep and walked at full speed, and the river,
  the lake, and the spring pool are too deep to wade into. A curb of rough
  stones lines every bank beside the deep water, as on a chasm's rim, so a
  click into the deep water walks the character to the curb and no further,
  or around through the ford or over the bridge. A character that steps off a
  higher floor beside a bank, such as an end of the bridge or the terrace's
  edge, can land in the deep water and walks out of it along its bed. The bank
  between the terrace and the river leads out over the bridge's east end. Short ramps lead up onto the bridge,
  which crosses the river dry, high above the water, between rails that keep
  everyone on its deck; the river runs on below it, high enough for a
  character who fell into the river to walk below it. The rivers flow
  downstream, slower along their banks, and foam over the ford and before the
  brook's lip; the brook falls into the spring pool, which churns where it
  lands. Water pours out of a stone mouth high in the north wall into the
  pond, which churns where it lands, and the lake's surface draws toward a
  low mouth of rough stones in the south wall, where it leaves the cave, and
  foams along it. The falling water stays in view when the camera cuts the
  wall away.
- A left click on a timber frame, on the ground inside it, or on a shaft's
  top, the mine's or the root cellar's hatch, takes the way through, as on a
  stair. The right-click menu offers
  `Enter the passage` at a framed mouth in a rock face, such as the mine mouth,
  `Go through the passage` at a frame inside a room, such as the mine's, which
  leads back to the quarry, `Climb up the ladder` at a shaft's foot, and
  `Climb down the ladder` at a shaft's top on the surface, each with its
  `Examine` text, such as `A timber frame in the rock. A passage leads into the
  dark.`.
- A transition can lead one way only, so that its end in the new place is
  where characters arrive and never a way back. A character that walks onto that
  spot stays where it is, and its opening, if it has one, offers only
  `Examine`. On the surface such an end is a closed entrance: a hatch under a
  nailed lid, `A hatch under a nailed lid. It only opens from below.`, or a
  framed mouth with boards nailed across it, `Boards nailed across a timber
  frame in the rock. It only opens from the inside.`, which a character cannot
  walk into. A pit in the ground leads only down: `Jump down` takes it, and its
  `Examine` says `A pit in the ground that drops into the dark. There is no
  climbing back up.` The root cellar has both: its timber frame leads out to
  the boarded mouth outside the town's west wall, and the pit in the town's
  south-east part drops into its alcove, where nothing leads back up.
- As the character steps onto the lowest steps of the keep's cellar stair or
  the stairwell, or onto a stair's top, the picture fades to black within a quarter of a
  second, and it stays black until the
  character stands in the new place, then fades in over about a third of a
  second. The camera keeps its angle to the way the character walked. The HUD
  stays readable over the black, and a click meanwhile does nothing in the
  World.
- The cellars, the mine, and the caves are dark: everything beyond about 35 m fades into
  black fog, which is fully black at 70 m, the light falls faintly from
  straight above, and a faint warm light goes with the player's own character.
  Torches on iron stands and candles on the table and the altar light the rooms
  warmly around them; in the mine torches on iron stands light only the way from the entry to
  the hall and the hall itself, and the parts beyond are dark. The camera
  passes through the walls underground instead of being pulled in by them. Back on
  the surface the light matches the [current time of day](#day-and-night).
- A cellar and the mine open toward the camera as a building does: every outer
  wall that faces the camera drops to its 0.3 m base, and so does a length of
  the wall across the upper cellar, a post, or a pillar while, seen from above,
  it lies on the line between the character and the camera. The walls on the
  far side stand, so the player sees the whole floor over the walls on the
  camera's side, and turning the camera cuts the walls on its new side and
  brings back the others a second later. The mine's rock walls are cut piece
  by piece in the same way, so a rock wall seen along itself shows whole or
  cut, never in shards. Behind a cut rock wall lies dark stone that fades to
  black away from the room, so only a chasm looks like a hole; beyond a
  cellar's walls everything is black. The dark
  around the top of a stair up shows only from inside the room. A click over a
  cut wall or the rock walks the character to the floor behind it; the walls
  still keep everyone inside.
- Other players see a character that goes through vanish, and see it appear
  where it arrives once it comes within their view. The cellars' and the
  mine's walls keep everyone inside.
- A character that leaves the game in a cellar or the mine comes back there.
- A character that dies underground respawns at the World spawn in the town, as
  after any [death](#death).
- A Mob never follows through a transition, and a character that goes through
  loses its target and its attackers.
- An admin teleport into another place goes black at once and fades in after
  about a third of a second as well.

## Debug Menu (F2)

- F2 opens and closes the Debug menu in the top-right corner, and its `X` button
  closes it too, and so does `Escape` when it is the newest window. It is closed
  when a World scene loads. Its values refresh four times a second.
- The menu has five tabs:
  - **Overview**: the player's position, the `Place` it stands in, the id of
    its place in the World's `world.json`, such as `surface` or
    `quarry-mine`, or `No place` when the position lies in none, facing,
    collision chunk, and water depth with the wading speed, the ground under
    the pointer, `Copy player` and `Copy pointer` buttons that put `x, y, z` on
    the clipboard, `Copy player` with the place after it as `x, y, z (place)`,
    a quick check of the frame, ping, latest
    snapshot, and connection, and what the world shows for debugging.
  - **Performance**: FPS against a 60 FPS budget, frame average, p95, and
    maximum time, resolution, quality, VSync, Unity memory, and the managed heap.
  - **Network**: connection state, character, shard, World, worker, runtime, UDP
    endpoint and protocol, the observed server tick, round trip time, snapshot
    age and observed rate, application packets and payload in and out,
    estimated snapshot loss, and known entities. Its `Build` section shows the
    environment with its DirectoryService address, the address the client uses and
    whether it was overridden at start, and the build stamp. Its `Content` section lists
    each content file the client currently uses, by kind and id, with the
    first 8 characters of its revision and where it came from, `bundled`,
    `cache`, or `downloaded`, and whether the client fell back to its bundled
    set, with the code and reason.
  - **Movement**: the authority, tick and snapshot rates, the walk speed, carry
    weight and capacity, item-state revision and movement percentage, pending
    predicted inputs, reconciliations and hard snaps, the latest correction, the
    current route and waypoint, and the latest route plan with its search size
    and time.
  - **Abilities**: a check beside the ability bar, with the current combat
    target and one button per development ability, `ability.heavy_strike`,
    `ability.fire_bolt`, and `ability.mend`, which uses it on that target, as
    [Combat](#combat) describes. `Last result` shows the worker's answer, such
    as `ability.heavy_strike: used` or
    `ability.fire_bolt: ability_weapon_required`, `Cast` the character's
    running cast, such as `ability.fire_bolt until tick 1360, 1.2 s left`, or `none`, and
    `Cooldowns` the running cooldowns in seconds, the global cooldown as
    `global`, and `Item cooldowns` the running cooldown groups of items, such
    as `potion 41.5 s`. The client checks
    nothing itself, so every refusal shows its code there. Its `Ability bar`
    section stays as a check beside the Abilities window: `Bar` lists the filled slots as the worker sent them, `Slot` steps
    through the ten slots, one button per development ability places it in the
    chosen slot, `Clear slot` empties it, and `Last change` shows `stored` or the
    refusal's code with its text, such as
    `ability_bar_rate_limited: You are changing your ability bar too fast.` One
    change runs at a time: a press while the last change waits for the
    worker's answer sends nothing, and the status line says
    `Your ability bar is still being saved.`
- `Show in the world` on the Overview tab has three settings. The first two are
  off whenever the client starts, and the third is off by default:
  - `Collision around you` draws the baked collision in a square 48 m wide
    around the player while the menu is open: green for walkable ground, yellow
    for surfaces too steep to stand on, red for boxes that block movement and
    sight, orange for boxes that block movement only, such as resource nodes,
    purple for boxes that block sight only, blue for water surfaces, and pink
    for the deep water edges. It is the collision the planner, the prediction,
    and SimulationWorker use.
  - `Path you follow` draws the rest of the current route in cyan.
  - `Tint bodies: you purple, players orange, bots blue` is kept between
    sessions.
- The footer shows the status and `Leave Shard`.
- The Debug menu shows only what the client itself observes. SimulationWorker
  CPU, memory, total population, bot population, capacity, and internal tick
  timing stay server-side and are not sent to game clients.

## Admin Menu (F3)

- A release build has no Admin menu; F3 does nothing there.
- F3 opens and closes the Admin menu below the player frame; its `X` button and
  `Escape`, when it is the newest window, close it too. Its tools work only
  against a SimulationWorker in the Development environment that allows them, as
  the local stack does; see
  [Development Admin Tools](SERVICE_FEATURES.md#development-admin-tools). Such a
  worker sends the character's admin state after every join; without it the menu
  greys out its tabs and says that the tools are off.
- **Look** steps through the stored body model, every appearance slot, every
  paint category and slot, and the hair, with `none` where a character may go
  without, and shows whether a player chooses each at creation only or in the
  game too. A Development GameService stores the change, and the new look shows
  when the worker sends it back.
- **Movement** sets the walk speed to 1x, 2x, 3x, 5x, or 10x. The character walks
  at that speed without corrections until it leaves the World, and a reconnect
  of the same session keeps it.
- **Movement** also teleports: `Pick a spot`, then a left click on the ground, or,
  while the menu is open, `Teleport here` in the right-click world menu. `Escape`
  cancels a pick. SimulationWorker moves a living character onto walkable ground
  inside the World and shows it there to everyone who sees it, as a respawn does.
- **Combat** shows the character's health and mana, fills both with
  `Restore health and mana`, and switches `Invulnerable`, which makes hits leave
  its health as it is until the character leaves the World.
- **Storage** opens the Bank or Recovery Storage in the storage window beside
  Inventory without an NPC, as the development worker allows.
- **Level** shows the character's level and experience, such as
  `Level 12, 340 / 910 XP` or `Level 200, highest level`. `Set level` sets a
  level from 1 to 10,000, which starts with no experience inside it, and
  `Grant experience` grants 1 to 1,000,000,000 experience, which levels up as far
  as it reaches; GameService refuses a level above the highest level of the
  [progression rules](../content/README.md#progression-rules). A number
  outside these bounds sends nothing and says so, and the tab shows the answer
  to its last request, `Done.` or the reason it was refused. A raised level
  shows the level-up like a kill, a lowered one shows none.
- **Gold** shows the character's balance, such as `12,500 gold`, and
  `Grant gold` adds 1 to 1,000,000,000 gold to it, which a Development
  GameService credits with an `admin_grant` ledger row. The balance in the
  Inventory window changes with it. A number outside these bounds sends nothing
  and says so, and GameService refuses a grant that would take the balance above
  1,000,000,000,000; the tab shows the answer to its last request, `Done.` or
  the reason it was refused.
- **Time** previews [day and night](#day-and-night) on this client. Drag the
  slider, step one minute in either direction, or select `Sunrise`, `Noon`,
  `Sunset` or `Midnight` to hold that time. Play at `1x`, `10x` or `60x`
  and use `Pause` to freeze the light. The preview continues with the menu
  closed. Choose `Resume world time` to return to the shared clock. Leaving
  the World or losing admin access also ends the preview. Other players see
  no change.
- **Quests** lists every quest by title with the character's state, such as
  `available`, `needs an earlier quest`, `active, step 1 of 2`, or `completed 2
  times, available again`. `Accept` takes a quest around its giver, level, and
  earlier quests. An active quest offers `Complete step`, `Make ready`, which
  completes every step up to the turn-in, and `Complete: <objective>` for each
  objective of its current step; completing a collect objective gives the
  items it lacks. `Reset` forgets a quest the character has or completed, and
  takes its quest items; `Reset with follow-ups` also forgets the quests that
  need it, and `Reset all quests` forgets everything. The quest log, the
  tracker, the markers, and the game messages follow every change.
- The footer shows what the worker answered, such as
  `Teleport to 85.0, 1.9, 80.0: done.` or the reason a tool was refused.

## Carry Weight And Encumbrance

- A character can carry 2,000 weight units, plus the capacity bonus of its
  equipped Bag. Items in Permanent inventory and in the equipped Bag count;
  equipped items, the Bank, Recovery Storage, and corpses do not. The full rules are in
  [Carry Weight And Encumbrance](INVENTORY_AND_DEATH_LOOT_DESIGN.md#carry-weight-and-encumbrance).
- Up to full capacity the character walks at full speed. Above it the speed
  falls evenly to 20 percent at the 140 percent hard cap. No action may carry the
  character past the hard cap. A character above it, such as one from older
  data, still joins and moves at 20 percent speed, and may only lighten its
  load.
- The inventory's carry meter and the Debug menu's Movement tab show the current
  weight, capacity, load, and movement speed.

## Player Inventory Foundation

The inventory has three windows, each with its own close button. `C` opens and
closes Equipment, `B` and `I` open and close Inventory, and the storage window
opens by itself beside Inventory when an NPC's Bank, Recovery Storage, or trade
opens, or a corpse opens. `Escape` closes an open dialog first and then one
window per press, the newest or the last clicked first. Each window has a fixed
place: Equipment at the left edge,
Inventory at the right edge, and the storage window to the left of Inventory.
Opening or closing one never moves another. The world beside and between the
windows works as when they are closed: a click walks or attacks, a held button
steers the walk, a right-click opens the world menu, and the wheel zooms. A click
or scroll on a window never reaches the world.

- **Equipment** shows the character in 3D in the middle, standing on a pedestal
  in its idle, dressed in what it wears and holding its weapons but not the tool
  it gathers with. Dragging across the character turns it around. The head,
  shoulders, body, legs, and feet slots stand in a column on its left, the neck,
  hands, both rings, and Bag slots in a column on its right, both columns as far
  from the window's edge, and main hand, off hand, ammunition, and tool close
  together in a row below. A slot shows no name; hovering an empty slot names
  it, such as `Neck`. The header shows how many slots are filled, such as
  `9 / 14`. The back slot is hidden, and no item equips to the shoulders slot
  yet. A slot the catalog adds later appears in a row below. While a hood that
  can be lowered is worn, a small hood button beside the head slot lowers or
  raises it. Below the slots, under a line, the stats block shows the
  character's [Gear Power](GAME_DESIGN.md#gear-power) as a whole number, such
  as Gear Power 44, or Gear Power 38 for the Iron Sword's 37.5, with equipped
  arrows counted while a bow that fires them is in hand, such as Gear Power 40
  for the Training Shortbow with Bronze Arrows, and then every
  [gear stat](GAME_DESIGN.md#gear-stats) in the order of the stat catalog, in
  two columns of six: the stat's name at the left and its value at the right,
  such as Health 60, a chance with a percent sign, such as
  Block Chance 10 %. Armor and Magic Defense add below their value, in a
  quieter grey, the share they take off a hit of 10, such as
  15 % off a hit of 10, because the share depends on the size of the hit; a
  defense of 0 shows no such line. The
  server computes every number, the block follows every equip at once, together
  with the health frame's new maximum, and while the character waits for its
  first numbers the block shows only its line.
- **Inventory** has a search field, the carry meter, the 20 Permanent Inventory
  slots in four rows of five without a heading, the equipped Bag's slots below
  them in the same columns under the Bag's name, such as
  `TRAVELER'S PACK 2 / 7`, and the balance with a coin at the bottom, such as
  `79 Gold`. The window grows with the Bag.
- **The storage window** shows the Bank, Recovery Storage, a corpse, or a
  vendor, with a tab for each one that the open NPC offers. Its title names the
  NPC, the corpse, or the storage. Recovery Storage heads each delivery with its
  source, such as `Recovered: consumed insurance` or
  `Recovered: protected on death`.

Every slot has the same square shape and thin neutral rim. An occupied slot
shows the item over tinted stone that fades toward the center. Hovering lights
the inside edge softly. The stack quantity sits in the lower-right corner,
with a `P` or `I` badge at the top for protection on death or insurance.
A grey cube stands in for missing art. An empty equipment slot shows a faint picture of what it takes,
such as a helmet or a ring, and an empty specialized Bag slot a picture of its
type, such as a potion or arrows. An empty equipment slot that an equipped item
blocks, such as the off hand next to the two-handed Training Shortbow, shows a
lock. Hovering a slot shows a tooltip with the item name, category, quantity and
stack limit, weight, equipment slots and blocked slots, a weapon's own damage
in three lines, its range, its speed in seconds between two attacks with two
decimals, and the damage per second that the two give with one decimal, such
as `11-19 Damage`, `Speed 2.40`, and `6.3 damage per second`, for a weapon
that fits the off hand, such as the Iron Sword, the share of its damage it deals
there, `Off hand: 50% damage`, and for a staff its cost, `5 mana per attack`, at the same place for ammunition what it adds to
every shot, such as `Adds 1-3 Damage` for the Bronze Arrow, or no line for
ammunition that adds nothing, one line for every [gear stat](GAME_DESIGN.md#gear-stats) the item
gives, such as `+4 Armor`, `+1 % Dodge Chance`, or `-3 Magic Power`, in the
order of the stat catalog, the item's [Gear Power](GAME_DESIGN.md#gear-power)
as a whole number, such as `Gear Power 35` for the Training Shortbow, or
`Gear Power 38` for the Iron Sword's 37.5, unless it rounds to 0, for
ammunition instead what it gives with the weapon in the character's main hand
that fires it, such as `Gear Power 5 with Training Shortbow`, and no such line
with any other weapon
or none, active policies with their source,
such as `Insurance NPC`, `Quest grant`, or `Catalog rule`, the destruction
restriction, and the slot location; no tooltip shows while an item or an ability is dragged. The stats of equipped gear count in combat, as
[Combat](#combat) describes. Healing Power increases the amount [Mend](#abilities-and-casting) restores.

The search field dims every item whose name or category does not contain what
you type, ignoring case, in all three windows. While it has focus, keys are
text, and `Escape` leaves the field and keeps what you typed.

The carry meter spans zero to the 140 percent hard cap with a marker at full
capacity. It is cyan up to full capacity, amber while movement is slowed, and red
at the hard cap. Above it the window shows weight and capacity, such as
`1040 / 2500`, and the load and movement speed, such as
`Load 41.6% | Move speed 100%`.

Items move by drag and drop:

- Drop an item on a valid container or equipment slot. Valid targets light up
  green and invalid ones red. The dragged item's icon, with its quantity, trails
  below and to the right of the pointer, so it never hides the target, and the
  slot it came from fades until the drag ends.
- While you drag an item that can be equipped, every equipment slot that takes
  it glows softly in gold, such as both ring slots for a ring, so you see where
  it goes. The glow ends with the drag.
- Dropping onto an occupied slot merges compatible stacks and otherwise swaps
  the two items when each fits the other's slot. On an occupied equipment slot, a
  stack of the equipped item tops it up, and another item equips and sends the
  equipped one to the slot the new item came from.
- Hold `Shift` while you start dragging a stack to drag half of it, rounded
  down; the rest stays. The dragged icon shows the half, and dropping it moves
  it at once.
- `Ctrl`+click a stack to choose how many items to take. A small `SPLIT STACK`
  window asks, from one up to all but one, starting at half; `Enter` confirms and
  `Escape` cancels. The chosen part then rides on the pointer until you click the
  slot where it goes. A slot that refuses it says why and the part stays on the
  pointer; a right-click, a click beside the windows, or `Escape` puts it back.
  While the part rides on the pointer, a click never walks or attacks.
- A part of a stack goes into an empty slot or tops up a compatible stack, such
  as half of the arrows onto the equipped arrows or onto the arrows in the Bag's
  ammunition slot. A part of your arrows also fills the empty `Ammunition` slot
  as a new stack, and a part of the equipped arrows goes back the same ways. A
  part never replaces an item and never swaps. A part of a player corpse's
  arrows goes into the `Ammunition` slot the same ways.
- Drop an item outside every window to destroy it. A dialog asks
  `Destroy <name>?` first; an item that may not be destroyed, such as a protected
  quest item, says why instead. Destruction takes the whole stack, so a dragged
  half dropped outside asks you to drag the whole stack.
- The ammunition slot holds one stack of up to 1,000 arrows.
- An item cannot be equipped into a slot that an equipped item blocks, such as
  the off hand next to a two-handed bow, or while it would block an occupied
  slot. An item whose level requirement is above the character's level cannot be
  equipped either; every item requires level 1 for now.
- Dropping any item of a Recovery delivery claims the whole delivery.

A right-click moves an item to where it belongs, as a shortcut for a drag:

- An equippable item in Permanent inventory or the equipped Bag equips: it
  takes the first free compatible slot, such as Ring 1 and
  then Ring 2, or else replaces the item in the first compatible slot, which
  swaps into the slot the new item came from. A slot that an equipped item
  blocks is not free, such as the off hand beside a two-handed bow, staff, or
  greataxe: it is used only when no other compatible slot works. A second Iron
  Sword thus goes into the free off hand beside the first, and beside a shield
  it replaces the sword in the main hand; beside a bow it replaces the bow in
  the main hand, the bow takes the sword's place, and the off hand stays empty.
  Equipped items that block the slot
  move to the inventory first, so a two-handed bow takes the shield off. Arrows of
  the equipped kind top up the equipped stack.
- An equipped item goes to the inventory.
- While the Bank tab shows, every one of your own items goes to the Bank, and a
  Bank item comes back to the inventory.
- Any item of a Recovery delivery claims the whole delivery into Permanent
  inventory.
- A corpse item takes a free compatible equipment slot, or tops up equipped
  arrows, but never replaces an equipped item; anything else goes to the
  inventory. A corpse Bag takes an empty Bag slot together with its contents.
- While a vendor's tab shows, a carried item goes into the `Sell` slot, where you
  confirm the sale as after a drag.
- The inventory fills as a purchase does: whole items top up a stack first, then
  take a free slot, matching specialized Bag slots first, then Permanent
  inventory, then general Bag slots.
- A right-click that has nothing to do, such as on an ore with no Bank open, says
  why in the game messages at the lower left.
- `Shift`+right-click sends half of a stack, rounded down, the same way, and the
  rest stays. Like the whole stack it tops up a stack of its kind first and
  otherwise takes a free slot: in the Bank while the Bank tab shows, in the
  inventory from the Bank, the ammunition slot, or a corpse, and into the `Sell`
  slot with that quantity while a vendor's tab shows. Carried arrows top up the
  equipped arrows or fill the empty `Ammunition` slot. On a single item
  `Shift`+right-click does what right-click does.

Every item move shows at once: moving, swapping, merging, splitting, equipping
and unequipping items and Bags, destroying, claiming a Recovery delivery,
looting, `Loot All`, depositing, rearranging a corpse, swapping Bags with a
corpse, and buying or selling at a vendor. The item lands where you drop it and
the balance changes before the server answers, and you can keep going while up
to eight moves wait. The server still decides every move. When it rejects one,
every waiting move is undone, the items jump back and flash red for 1.5 seconds,
and the game messages say `Item move undone:` with the reason. For a saving
outage, an open Inventory, Equipment or Bank window shows the refusal in
place. Otherwise the game messages show the refusal by itself.
A new stack from a
split, a purchase, or a partial loot, and the contents of a Bag you just
equipped, can be used once the server has confirmed them, a fraction of a second
later. Committed changes update the inventory directly, and opening the Bank or
Recovery tab shows them without reloading. A client whose item catalog does not
match the server's says that a client update is required and shows no stale
items.

Using the Bank and Recovery Storage needs an open interaction with an NPC that
offers them, such as Mira the Quartermaster; walking out of range or losing line
of sight closes the interaction, its storage window, and the access. In the
Development environment, the local stack lets both be used from anywhere, and
the Admin menu's (`F3`) `Storage` tab opens them without an NPC, so item flows
can be tested anywhere on the map; insurance always needs the NPC.

## Corpses And Looting

A player corpse lies where and as the character fell, in the last pose of its
death, in its body and look, wearing the garments still in it. A wolf lies on
its side. A Rabbit folds its legs, closes its eyes and settles on its side.
A Scorpion folds its legs and drops its tail to the ground. A Reef Crab
sinks onto its belly with the shell uppermost and both claws on the sand. A
corpse without a model of its own is a capsule. A player corpse lasts 5 minutes,
also when it is empty. A Frostwolf, Scorpion or Reef Crab leaves a corpse for 2 minutes,
and the Frostwolf Alpha's lasts 10 minutes.

When someone tags a Mob, players outside that character's party at the
first hit see a grey nameplate. They may still fight it. At death the
eligible players nearby share the kill. The Frostwolf Alpha gives damage
dealers and qualifying healers individual credit. See
[Shared Kills](SOCIAL_SYSTEM_DESIGN.md#shared-kills).

Everyone sees one body. Open it to see your own share. A body with loot
only for others offers you just `Examine`. A Mob with no credited player
leaves public items. Player corpses are open to everyone.

Left-click a corpse, or choose `Loot Corpse of <name>`, to walk to it and open
it. An open corpse shows in the storage window beside Inventory, which opens with
it; the window's close button or `Escape` closes the corpse. The window's title
names the dead character or creature and its header the time the corpse expires;
a long name shrinks and is cut short with `...` so it never covers the time.
The corpse shows its equipment, general inventory, and Bag contents once its
complete state has arrived, and `Close` and `Loot All` below them.

- Drag whole items into Permanent inventory or the equipped Bag, or drag
  carried items back into compatible corpse slots. `Shift` drags half a stack
  and `Ctrl`+click carries a chosen quantity, in either direction, also straight
  into the `Ammunition` slot. A creature's corpse gives whole items only, so its
  stacks always move whole, `Shift`+right-click on them does what right-click
  does, and nothing is put into it or moved inside it. The server refuses
  anything else with "A creature's corpse gives whole items only.", for the
  corpse of a common creature and of a boss alike.
- Items can be dragged between empty or occupied slots in any corpse section.
  Compatible stacks with room merge. A whole item that cannot merge swaps with
  the item on the occupied slot only when both slots accept the other item and
  the result stays within the hard cap. Every corpse equipment slot shows its
  equipment type and accepts only a compatible item.
- Drag a whole corpse item onto a compatible equipment slot to equip it straight
  from the corpse: an empty slot equips it, equipped arrows of the same type are
  topped up, and an occupied slot swaps your equipped item into the corpse slot
  the loot came from.
- Dropping a corpse Bag onto your occupied Bag slot swaps the two Bags with their
  contents, and onto your empty Bag slot equips it with everything in it. An
  empty corpse Bag, such as a spare one from the corpse inventory, drops into an
  empty slot like any item.
- A live Mob corpse, such as a Frostwolf's, cannot take an item back, so its loot
  fills an empty slot or tops up a stack of the same item in the inventory or
  the equipment, but never swaps, and it gives only whole stacks.
- Bank and Recovery Storage items cannot enter a corpse, and an equipped item
  enters one only through a swap.
- `Loot All` takes everything that fits in one server operation: the corpse
  equipment first, then the corpse inventory, then its Bag contents. An
  equippable item takes a free compatible equipment slot, and equipped arrows
  are topped up; the rest goes into the inventory as a right-click would place
  it, also as part of a stack when the whole stack does not fit. A corpse Bag
  with items takes an empty Bag slot with everything in it; when you already
  have a Bag, its contents come first and the emptied Bag follows. Whatever does
  not fit in a slot or under the hard cap stays in the corpse.

Every corpse transfer and rearrangement shows on both sides at once, and other
players looking at the same corpse see it change. Several players may open the
same corpse, and the dead character loots by the same rules as everyone else.
A live Mob corpse closes for every viewer once its last item is taken, and any
corpse closes when it expires or when the viewer dies. The storage window then
closes, and the game messages name the reason, such as `The corpse is empty.` or
`The corpse expired and is no longer available.` Closing the view yourself
leaves no message. A refused loot, such as one past the hard cap, says its reason
in the game messages while the corpse stays open.

## Death

A character at 0 health dies. Above every open window, `You died` counts down
`Respawning in <n> s` from 5 seconds, and the character then respawns at the
World spawn with full health and mana. What happens to its items follows the
[Player Death Partition](INVENTORY_AND_DEATH_LOOT_DESIGN.md#player-death-partition):

- Currency stays with the character.
- Items protected on death, and insured items that would otherwise be lootable,
  go to Recovery Storage; insurance is used up only when it actually protects an
  item.
- Everything else from Permanent inventory, the equipment, and the Bag goes into
  the corpse at the place of death, where anyone may loot it for 5 minutes.
  Whatever is left when it expires is destroyed.

The inventory shows the moved items at once, without a new login. A death that
leaves more weight than the hard cap allows, because the equipped Bag's bonus
went with the corpse, still happens; see
[Carry Weight And Encumbrance](#carry-weight-and-encumbrance). A worker restart
keeps player corpses until they expire. Development testing can also create a
real corpse from an offline character with the development item tools; see
[Inventory Item Grants Window](MANUAL_TESTING.md#inventory-item-grants-window).

## World Actors And Interaction

- NPCs offer services. Mira the Quartermaster offers dialogue, trade, the
  Character Bank, Recovery Storage, insurance, quests, and crafting, the City
  Guards dialogue and training, and Sergeant Hale at the outpost of Development
  World 2 quests. Every NPC and resource node is invulnerable.
- See [Mobs In The Development Worlds](#mobs-in-the-development-worlds) for
  hostile, defensive and passive creatures.
- Resource nodes are gathered: Iron Veins and Oak Trees; see
  [Gathering](#gathering).
- Choosing an option of a target walks the player to about 2.5 m from it, and
  the interaction opens within 3 m and stays open up to 3.5 m while the target is
  in sight, as
  [Interaction Targeting And Input](NPC_AND_MOB_SYSTEM_DESIGN.md#interaction-targeting-and-input)
  describes. The interaction panel says `Walking to <name>...` meanwhile. A new
  option elsewhere cancels the walk. `Escape` stops the walk and closes the
  active NPC interaction once its panel is the newest thing open, and the open
  corpse with its window; a message the panel shows alone, it dismisses.
- A player has one active interaction at a time, including a corpse view, and
  several players may use the same target at once.
- The interaction panel lists only the capabilities the server returned when the
  interaction opened. `Character Bank` and `Recovery Storage` show as
  `Open Character Bank` and `Open Recovery Storage`, because they open the
  inventory with that storage; `Trade` opens it with the vendor; each stays
  usable while the interaction is open.
- `Insurance` lists the character's insurance-eligible items, each with
  `Insure: <item>` or `Insured, remove: <item>`. The inventory and Recovery
  Storage show the result. `Quests`, the first option at Mira and Sergeant Hale,
  opens the [quest dialog](#quests) again.
- Talk, crafting, and training answer that they are not available yet; they
  never pretend to succeed. Crafting is not implemented.

## Quests

Mira the Quartermaster and Sergeant Hale give the quests of Development World 2,
which [Game Content](../content/README.md#quests) lists. Every quest is
personal, and its progress survives death, leaving, and Shard switches.

- Left-clicking a quest NPC opens the quest dialog at the left edge of the
  screen, or beside the Equipment window while that is open, titled with the
  NPC's name. It lists what the NPC has for the player
  now: `? <quest> (Complete)` for a quest ready to turn in there, a talk-to or
  hand-over objective that names the NPC, `! <quest>` for each quest the player
  may accept, `<quest>: lost items` when the player no longer has a start item
  of a quest the NPC gave, and `? <quest> (in progress)` for a quest the NPC
  completes later. A quest that needs another quest first, or a higher level,
  is not offered.
- Choosing an entry shows the quest's text, below it
  `Recommended Gear Power 250` when the quest's author recommends one, the
  current objectives with their progress, such as `Frostwolves slain 3/5`, and
  the rewards: Gold, items, and
  the items to choose one of. An offer already counts the carried items of a
  collect objective, such as `Wolf Pelts 1/3`. `Accept` takes the quest and gives its start items,
  `Complete` turns it in once a reward is chosen and the rewards fit, which the
  dialog otherwise explains in red, such as
  `Make room in your bags for the rewards first.`, `Continue` finishes a talk,
  `Hand over` gives the asked-for items once the player carries them, and
  `Ask again` gives back lost start items. `Back` returns to the list. A refused
  action shows its reason in red, and the dialog closes when the interaction
  ends. `Escape` closes the dialog alone and leaves the interaction open.
- Credited kills and gathering yields count for the objectives that ask for
  them, and collect objectives count the carried items. A quest item that a Mob
  drops lies in the corpse of the player whose quest needs it.
- The game messages report every change: `Quest accepted: <quest>`, progress
  such as `Frostwolves slain 3/5` or, for carried items, `Wolf Pelts 2/3`,
  `Quest updated: <quest>` when a quest moves to its next step, after the last
  count of the step it finished, such as `Iron Ore mined 5/5`,
  `<quest> is ready to turn in.` once a quest is done, also when looting its last
  item finishes it, `Quest completed: <quest>` or `Quest abandoned: <quest>`,
  and `<Mob> dropped <item> for <quest>.` when a Mob leaves a quest item in its
  corpse for the player.
- `L` opens the quest log beside the quest dialog. It lists the active quests
  by title with `ACTIVE n / 25`, a quest that is done marked `(Ready)`.
  Choosing one shows the current objectives with their progress, `Ready to turn
  in.` when it is done, and the quest's text, with `Abandon` below; choosing it
  again hides them. Under `COMPLETED` the log lists the completed quests, a
  repeatable one with how often it was completed.
- The quest dialog and the quest log start at the height of the inventory
  windows and never cover the bars, their line, the cast bar, or the rise of a
  gained `+N XP` label, on any screen size and also after the game window
  changes its size while they are open. A window that stands over the bars,
  such as the log or a dialog beside the Equipment window, ends above them, and
  the dialog at the left edge of the screen grows down to just above the
  experience bar's row; what does not fit scrolls.
- `Abandon` asks `Abandon <quest>? Its progress and its quest items are lost.`
  and abandons the quest from anywhere once confirmed: its progress and every
  item it gave or dropped leave, also from the Bank and Recovery Storage, and it
  can be accepted again. A refusal shows its reason in red in the log.
- The unframed tracker below Social shows up to six active quests by
  title with their current objectives, or `Ready to turn in`, and how many more
  the quest log holds. It hides without active quests, stays while the quest
  log is read again, and takes no clicks.
- A marker over each quest NPC within 40 m tells what waits there: a yellow `!`
  for a quest to accept or lost start items to ask for again, a grey `!` for a
  quest that only needs a higher level, a yellow `?` for a quest to turn in,
  something to talk about, or items to hand over once the player carries all of
  them, and a grey `?` for an active quest the NPC completes later or a
  hand-over the player does not carry enough for yet. The most urgent one
  shows, in that order from a yellow `?` down to a grey `!`. A farther marker
  is smaller, and markers take no clicks.

## Currency And Vendor Trade

- Every character has a persistent balance of one currency, Gold. A new
  character starts with 100 Gold. The bottom of the Inventory window shows the
  balance, such as `1,250 Gold`.
- Currency is not an item. It takes no slot and no weight, and it stays with the
  character on death.
- Mira the Quartermaster offers `Trade`, in her right-click menu and in her
  interaction panel. Choosing it opens the storage window beside Inventory on its
  `Trade` tab, titled `General Store`, with the current balance. Trading works
  only while the interaction stays open; walking out of range closes it and the
  window.
- The General Store sells arrows, a healing and a mana potion, food, both
  gathering tools, clothes, a helm, the melee and magic weapons, and the shield
  at 100 percent of each item's value, with unlimited stock. Its offers are the vendor profile
  `content/items/vendors/vendor.city_general_store.json`, and the item values
  are in the item definitions; see
  [Vendor Profiles](../content/items/README.md#vendor-profiles).
- The `Trade` tab shows the balance, then every offer in catalog order with its
  icon, name, unit price, a quantity field, and a button that names the total as
  you type, such as `Buy 50 Gold`. Without an open vendor interaction the tab
  says to talk to a vendor, such as Mira, and choose `Trade`.
- A purchase goes into carried storage. It first tops up existing stacks, then
  fills free slots: matching specialized Bag slots, Permanent inventory, and
  general Bag slots. A purchase that does not fit,
  that the balance cannot pay, or that would pass the hard cap is refused without
  a partial result.
- To sell, drag a carried item from Permanent inventory or the equipped Bag onto
  the `Sell` slot, choose a quantity, which defaults to the
  whole stack, and confirm `Sell <n> for <total>`, or press `Cancel`. The
  vendor pays 40 percent of the value, rounded down on the total, and part of a
  stack can be sold. A sale worth 0 Gold after rounding is refused. Equipped and
  banked items, protected and insured items, quest items, non-empty Bags, and
  items without a value are refused. There is no buyback: a sold item is
  destroyed.
- Prices are fixed. The client shows the price it expects, and the server refuses
  the trade if the price no longer matches. A purchase or sale changes the
  balance and the items together and is recorded, so trades persist.

Known limitations: one vendor with one profile, no buyback, no stock limits, and
no trading between players. The pricing rules are in
[Vendor Trades](INVENTORY_AND_DEATH_LOOT_DESIGN.md#vendor-trades).

## Gathering

- Iron Veins and Oak Trees are resource nodes. Development World 2 has seven
  Iron Veins in the quarry southeast of the town, five more in the side drift
  of the mine below it, and four Oak Trees in the oak
  grove south of the town, and Development World 1 has nine Iron Veins east of
  the spawn.
- An Iron Vein is grey faceted rock with chunky rust-orange iron ore that shows
  from every camera angle. A depleted vein keeps its rocks, now with broken flat
  tops and rubble around them, but without ore.
- An Oak Tree is a fantasy oak about 5.6 m high: a twisted trunk on thick roots, a
  broad crown of faceted green clumps, and large golden acorns hanging below it. A
  felled tree is a stump with a pale cut face and wood chips.
- Equip a gathering tool in the `Tool` slot and left-click a node, or choose its
  option in the right-click menu, such as `Mine Iron Vein`. The character walks
  into range, the interaction opens, and gathering starts. Each node needs its own
  tool kind: the Starter Pickaxe mines an Iron Vein, and the Woodcutting Axe chops
  an Oak Tree with `Chop down Oak Tree`. Without a gathering tool the panel says
  `Equip a gathering tool in the Tool slot to gather here.`, and with the wrong one
  gathering never starts and the panel names the tool it needs, such as
  `Woodcutting Axe required in the Tool slot.`
- Resource nodes are solid: characters and Mobs walk around a vein or an oak's
  trunk, and a click beyond one routes around it. A felled oak's stump and a
  depleted vein's rubble stay solid. Sight and arrows pass them.
- One click gathers continuously: one Iron Ore or one Oak Log every 3 seconds,
  shown as `Mine...` or `Chop...` with a progress bar and the gathered count. The
  yield enters carried storage by the same rule as a purchase.
- While a character gathers, it holds the tool of its `Tool` slot in both hands
  and swings it, two strokes per yield, and every player nearby sees it: the
  Starter Pickaxe, a curved iron pick with a blue ore crystal and a brass band
  with the rune Fehu, in an overhead stroke, and the Woodcutting Axe, a bearded
  axe with a golden oak leaf on its cheeks and a golden acorn at the butt, in a
  diagonal chop. A sword and a shield it holds are put away meanwhile, and the
  tool goes back to the `Tool` slot when gathering stops. A character that walks
  away stops swinging at once.
- Gathering stops when the node is depleted, the character moves, the interaction
  closes, carried storage is full, the yield would pass the hard cap, or the tool
  is no longer equipped. The panel shows the gathered count and the reason, and
  the capability button, such as `Mine`, starts again.
- Nodes are shared by every player on the Shard. A node holds 5 yields. When the
  last one is taken, it turns depleted for every player and everyone gathering
  from it stops. A depleted node stays visible but cannot be targeted, and it
  returns after 30 seconds. A worker restart restores every node to full.

Known limitations: two resource types, no Mining or Woodcutting experience or
level, and no success chance per cycle. The character swings in the direction it
faces, which is toward the node after it walked there, but it does not turn to a
node it already stands next to, and a stroke reaches about 0.7 m ahead whatever
the node's size. In the highest frames of the strokes some garments, such as a
shirt's sleeve on the female body or a raised hood, let the skin come through by
up to about 2 cm. A node's collision is an upright box aligned to the World axes,
so a round trunk collides as a square.

## Shard Chat

Press `Enter` to type in the last channel. Press it again to send, or
`Escape` to keep the draft. A refused message stays in the field.

| Command | Audience |
| --- | --- |
| `/s` or `/say` | Nearby players |
| `/p` or `/party` | Your [party](#parties) |
| `/shard` | Players on this Shard |

Use the channel filters in the lower left to hide messages. Turn off
Bubbles to keep Say in the list without showing it above the speaker.
Right-click a message for [social actions](#social-window).

## Social Window

Press `O` or choose **Social**. The shortcut rests while typing. Escape
leaves a text field first, then closes the window. An offline indicator
leaves gameplay available while the client reconnects.

- **Friends** shows the name used to make the friendship, status, confirmed
  character and Shard, or last visible time. Enter an exact character name
  and choose **Add friend**. The server introduces you by your current
  character or, at Character Select, your first character alphabetically.
- **Requests** shows sent and received requests. Accept, decline or cancel
  one here. **Blocked** lists account blocks by the name used to block.
  Confirming a block removes the friendship. Unblocking does not restore it.
- **Visible**, **Do Not Disturb** and **Invisible** follow the
  [privacy rules](SOCIAL_SYSTEM_DESIGN.md#presence-and-privacy). After five
  idle minutes, Away clears on keyboard or pointer activity.
- Right-click another player's Shard chat line to write a message,
  start a request or confirm a block. **Silence for this session** still works offline.
  **Unsilence all** leaves permanent blocks in place.

### Shard Invitations

Character Select shows the number of visible friends on each Shard and
up to two active names. **Full** means a worker is running but has no free
places. **Offline** means there is no live capacity.

In the World, open **Friends** and choose **Invite here** beside a friend
on another Shard or at Character Select. The friend opens **Requests** to
see your character and destination and chooses **Join Shard** or **Decline**.

Joining leaves the current World normally. **Cancel transfer** stops the
automatic join during the countdown. You can also choose another character
or Shard. Anyone can take the last place before you enter. If that happens
you stay at Character Select and can refresh or choose another Shard.
A [party invitation](SOCIAL_SYSTEM_DESIGN.md#members-and-invitations)
is a separate step after arrival.

### Private Messages

Open **Messages** to read your inbox, change who can contact you or
enter an exact character name. Choose **Message** beside a friend to
open the same conversation from any Shard. At Character Select use the
button beside **Write as** to switch between your characters. In the
World you write as the active character.

Type in the footer and press Enter or **Send**. The latest message
appears first. Use **Older** and **Newest** to page through history.
**Inbox** returns to the list. **Mute** turns off a conversation's
launcher badge. The Messages tab still counts unread messages. See
[private message rules and receipts](SOCIAL_SYSTEM_DESIGN.md#private-messages).

## Parties

Right-click a visible player and choose `Invite to party`. The invitation
appears below their own frame with `Accept` and `Decline`. Accepting the
first invitation starts a party. Up to four characters can play together.

- The crown marks the leader, who can invite more players and use `...` on
  a member's frame to choose `Make leader` or `Remove`. Anyone can use
  `Leave`. Leaving the World keeps a seat temporarily, as
  [Keeping A Seat](SOCIAL_SYSTEM_DESIGN.md#keeping-a-seat) describes.
- Each other member has a frame with name, level, health and mana, or a
  notice when dead or disconnected. Click a visible living member's frame
  to select them for Mend. Members cannot attack one another. On leaving
  the party the normal Shard rules apply immediately.
- [Shared kills](SOCIAL_SYSTEM_DESIGN.md#shared-kills) determine who gets
  credit, experience, quest progress and loot.

## Combat

Combat is target based and server authoritative:

- A character has one target, which the client keeps. A left click on a living
  Mob, on a non-member when the Shard allows player versus player, or
  `Attack` in its right-click menu, makes it the target and attacks it.
  The character walks into the range of its equipped weapon, a little inside it,
  such as about 9 m for the Training Shortbow, and attacks on the weapon's
  cooldown while it stands still. Moving between attacks is allowed. Without a
  weapon the character does not walk and reports `No weapon equipped`.
- An attack starts at once and releases when its weapon family's windup ends:
  the sword's blow lands after 0.35 s, the axe's after 0.6 s, the bow's arrow
  leaves after 0.8 s, and the staff's bolt after 0.15 s. A step, a new target, or
  anything else that would stop an attack before then cancels it: nothing is
  spent, and the next attack may start at once. A target that walks on during
  the windup is still hit while it stays within a quarter more than the weapon's
  range. An arrow or a bolt in flight still hits when the character moves on.
- A left click on another character that cannot be attacked, or on a Mob
  walking home, or `Select` in its right-click menu, makes it the target without
  attacking it, and ends an attack on another target.
- `Tab` targets the nearest eligible hostile, skipping party members.
  It considers living Mobs and, on PvP Shards, attackable characters
  within 40 m, in front of the camera and in sight from the
  character's eyes. Each further press goes on to the next nearest one that this
  round of presses has not picked, and after the last one it starts again from
  the nearest. A target that changes by anything other than `Tab` starts a new
  round. `Tab` keeps what the character does: while it attacks, it attacks the
  new target and walks into range for it; otherwise it only selects it. Without
  a hostile to pick, `Tab` does nothing.
- A flat ring on the ground under the target marks it, red for a hostile and
  green for a target the character cannot attack. It follows the target and is
  a little wider than the target's body.
- The target stays until the player picks another one, or releases it and ends
  the attack with `Escape` while no window, menu, or panel is open. Walking away,
  talking, gathering, and looting end the attack and keep the target, and so does
  an attack that the worker ends, such as one on a Mob that turns home. The
  target is also released when it dies or leaves the view, when the character
  dies, and when the connection ends or comes back.
- When the worker reports the target out of range, the character walks closer
  by itself, at most once a second, and 2 m closer each time the line of sight is
  blocked.
- A bow needs arrows of its family in the Ammunition slot. Every shot rolls the
  arrow's own damage range and adds it to the bow's roll, whatever the bow, as
  [Damage Calculation Order](GAME_DESIGN.md#damage-calculation-order)
  describes. Every shot spends one
  arrow, even when it flies at a target that died, and the inventory's
  ammunition slot shows the live arrow count, also 0 or 1, without redrawing the
  panel. An equipment change holds attacks for 1 second.
- The weapons:

| Weapon | Hands | Range | Damage | Every | Notes |
| --- | --- | --- | --- | --- | --- |
| Training Shortbow | Both | 10 m | 10 to 18 | 2.4 s | Needs arrows, which fly at 30 m/s; a Bronze Arrow adds 1 to 3, so a shot hits for 11 to 21 |
| Iron Sword | Main hand or off hand | 2.5 m | 11 to 19 | 2.4 s | A cut with a step in; a second one in the off hand makes a dual wielder |
| Iron Greataxe | Both | 2.5 m | 16 to 27 | 3 s | Carried by the right hip and swung with both hands |
| Oak Staff | Both | 10 m | 10 to 18 | 2.4 s | 5 mana per bolt; the bolt flies at 20 m/s |

- The Training Shortbow is held in the left hand and drawn with the right. Every
  attack turns the archer into a stance with the right foot back, draws the
  string to the jaw with an arrow on it while the bow bends, and looses that
  arrow at the release. A melee weapon in one hand without an attack of its own
  strikes with a step into a blow. The Heater Shield goes in the off hand.
  Weapons and shields show in the hands of their wearer, and
  everyone who sees an attacker sees its attack.
- A character with an Iron Sword in each hand is a
  [dual wielder](GAME_DESIGN.md#dual-wield). Each hand attacks every 2.4 s on
  its own, and the off hand strikes half an interval after the main hand, so a
  blow lands every 1.2 s, the main hand first. Whenever the attacking starts
  again, after a step, a new target, an equipment change, or a lost line of
  sight, the main hand strikes first and the off hand falls in half an interval
  behind, so the blows come every 1.2 s again instead of in pairs. An off-hand blow deals 50 percent
  of its roll and Power, rounded, before a critical hit doubles it, so the pair
  deals about one and a half times the damage of one sword. Both hands reach as
  far as the shorter weapon. A step or a new target cancels only the blow in
  its windup, and an equipment change holds both hands. A shield in the off
  hand makes no attack, and a sword in the off hand alone is no weapon. The
  Equipment window counts the off-hand sword's damage at half in the
  character's Gear Power, 18.8 for an Iron Sword, so two swords give 56.3,
  shown as 56; the sword's tooltip still shows its own `Gear Power 38`.
- The Oak Staff deals Normal damage like every weapon. A character without
  gear has 100 mana, and every bolt costs 5 mana when it leaves the staff. Without enough mana the
  attack status shows `Not enough mana`, the target stays selected, and the
  character casts again by itself once its mana is back. A character holds the
  staff upright beside its right hip, also while it walks, and every cast thrusts
  it toward the target while the other hand points at it. A glowing blue-white
  bolt leaves the staff's crystal.
- A character that attacks while standing turns to face its target.
- The player frame in the top left corner shows the character's name and
  level badge, health as a bar with its numbers, such as `50 / 60`, mana as a blue
  bar with `Mana 95 / 100`, the attack status, `In combat` while the character
  is in combat, and the live arrow count. While the character is dead it shows
  `Dead` and the respawn countdown. The attack status is one of
  `Attacking`, `Stop moving to attack`, `Out of range`,
  `No line of sight`, `Equipment changed`, `No weapon equipped`,
  `No ammunition`, `Wrong ammunition`, `Not enough mana`, or `Dead`; a character
  that does not attack shows none. A line with nothing to say takes no room,
  so the frame is shorter then. Health and mana numbers have a dark outline.
- The target frame at the top center shows the selected target's name, its
  level for a Mob, its health as a bar with numbers, and `In combat`,
  `Returning home`, or `Dead`, also for a target that the character does not
  attack. The health bar has a thin red border for a hostile
  target and a green one otherwise, and a line with nothing to say takes no
  room. It
  hides without a target; the attack status stays in the player frame. Every living Mob within 40 m of the character
  has a nameplate, also at full health: its name over a thin health bar with the
  health as numbers in it, such as `32/50`, and its level to the right of the
  bar, as tall as the bar. The level is grey for a Mob that gives the character
  no experience, as [Level And Experience](#level-and-experience) describes. The
  bar is red for an aggressive Mob, yellow for a defensive one and green for a
  passive one. It turns grey when your character is outside the [tagged group](SOCIAL_SYSTEM_DESIGN.md#shared-kills). When the
  health changes, the bar and its numbers slide to the
  new value in 0.3 seconds. A nameplate is full size within 10 m and shrinks to
  a little over half size at 40 m. It disappears when the Mob dies or walks out
  of range, and the nearest nameplate draws over farther ones. Nameplates and
  damage numbers are sharp white text with a black outline. The character and every other
  damaged living character in view within 60 m have a small health bar, green,
  amber below half, and red below a quarter. Every hit shows a white damage
  number that rises and fades over 1.1 seconds, above the nameplate on a Mob, and
  arrows and bolts fly to their target. When the target went through an opening
  during the flight, the number rises where it was last seen. A critical hit
  shows its number with an exclamation mark and larger, such as `30!`; a blocked
  hit adds `(Blocked)`, such as `25 (Blocked)` or `50! (Blocked)`; and a dodged
  attack shows `Dodged` in light grey instead of a number.
- A character is in combat until 5 seconds after its last attack or hit. Out of
  combat it regains 1 health and 1 mana every second. A respawn starts with full
  health and mana, and a login with the health and mana the character had when
  it left.
- A character without gear has 50 health and 100 mana, the base values of the
  stat catalog. The Health and Mana that its equipped gear carries raise the
  maximums, so the Leather Jerkin, with +10 Health, gives 60 maximum health.
  Equipping never heals: the maximum rises and the health stays, so the frame
  shows `50 / 60` until the regeneration fills it. Taking the gear off
  lowers the health and mana to the new maximums. A login with the gear on brings
  back health and mana above the base maximums as they were, and a respawn after
  a death, whose gear stays on the corpse, fills to the base maximums. A
  character saved with more health or mana than its maximum at login, such as
  after the base health was lowered, logs in at the maximum.
- The Equipment window shows the character's stats and Gear Power below the
  slots, as [Player Inventory Foundation](#player-inventory-foundation)
  describes.
- The other [gear stats](GAME_DESIGN.md#gear-stats) of the attacker and the
  target change every hit. The damage stays a whole number: every step rounds
  to the nearest whole number, and the block and the share of Armor or Magic
  Defense are taken together in one step:
  - Melee, Ranged, and Magic Power add damage per second to attacks of their
    style: 10 points add 1 damage per second, spread over the weapon's
    interval, so 20 Melee Power turns the Iron Sword's 11 to 19 into 16 to 24.
    The Power is added after the arrow's damage.
  - Critical Chance is the chance in percent, at most 40, that an attack is a
    critical hit, which deals twice the damage.
  - Dodge Chance, at most 10 percent, lets the target dodge an attack, arrows and
    magic too, which then deals nothing. A dodged attack deals, tags, and
    credits nothing, but it is still an attack: it puts both sides in combat,
    and a Mob that dodges it fights back or flees according to its brain.
  - Block Chance, at most 30 percent, lets a target that did not dodge block the
    attack, which takes 75 percent off it. No shield is needed.
  - Armor reduces the physical damage of Melee and Ranged attacks, and Magic
    Defense the damage of Magic attacks, by the share defense / (defense + 4 x
    the hit). Defense equal to the hit removes 20 percent, so Armor 100 turns a
    hit of 100 into 80, and four times the hit removes half. The hit measured
    is the damage after Power and a critical hit and before a block, so a hit of
    100 that is blocked against Armor 100 deals 20.
  - The attacker's Penetration takes its points off the target's Armor or Magic
    Defense first, never below 0.
  - A hit that is not dodged deals at least 1.
  - An arrow or a bolt keeps the strike it left with, so gear that the attacker
    changes while it flies changes nothing, and it meets the target's stats as
    they are when it lands.
  - A Mob can have Critical Chance, Armor, Magic Defense, Penetration, Block
    Chance, and Dodge Chance, which work for it as for a character: its bite
    can be critical and pass Armor with Penetration, and it can dodge, block,
    and reduce damage with Armor or Magic Defense. Today's Mobs have none of
    them, so their bites are never critical and they never dodge, block, or
    reduce damage. With the Leather Jerkin, Nasal Helm, Leather Boots, and
    Leather Gloves, 11 Armor, a Frostwolf's bites deal about 30 percent less.
- Dying is described in [Death](#death).

### Abilities And Casting

- Use an ability from the [ability bar](#ability-bar). Heavy Strike
  needs a Melee weapon in the main hand and a hostile target within
  the weapon's range and in sight, and the character must stand still. It
  deals 150 percent of one roll of the main hand's weapon plus 40 percent of
  Melee Power at once, 17 to 29 with an Iron Sword and no Melee Power, and twice
  that on a critical hit, before the target dodges, blocks, or reduces it as
  any hit. It costs no mana, cannot be used again for 12
  seconds, starts the 1.5 second global cooldown, and starts the attack on its
  target when the character was not attacking it. The caster plays its weapon's
  attack at once.
- Attacks and hostile abilities take turns. A blow, arrow, or bolt of the auto
  attack holds every ability for 0.8 seconds. A press in that time is not lost:
  the ability is used when the time is over. Heavy Strike and Fire Bolt restart
  the weapon's timer, so the next auto attack starts a whole interval later,
  2.4 seconds with an Iron Sword, and with two swords the blows then alternate
  again. An attack that winds up when the ability lands is cancelled. Another
  press takes the place of a waiting one, and Escape or an attack on another
  target drops a waiting Heavy Strike or Fire Bolt without a message.
- Fire Bolt needs a Magic weapon in the main hand and a hostile target within
  10 m and in sight, and the character must stand still. It has a 2 second
  cast: the cast starts the 1.5 second global cooldown at once but spends
  nothing, and while it runs the character makes no attack. At the end of the
  cast it costs 12 mana, cannot be used again for 8 seconds, and hurls a bolt
  that flies at the speed of the staff's own bolts and deals 30 fire damage plus
  80 percent of Magic Power when it lands, twice that on a critical hit. The
  staff attacks again a whole interval after the bolt left, or at once after a
  cancelled cast. Walking, a target that dies or can
  no longer be attacked, a change of equipment, and a weapon that no longer
  fits cancel the cast, and so does, at its end, a target out of sight or too
  little mana; a cancelled cast costs nothing and starts no cooldown of its own,
  but the global cooldown runs on. Changing the ability bar or the target does
  not cancel it. A character that casts can use no other ability. The caster
  plays its weapon's attack at the release as a placeholder, and the bolt, the
  same as the staff's own bolts, flies from the weapon to the target and lands
  with the damage. Other characters' casts do not show yet, only their release
  and bolt.
- Mend needs no weapon and no target. It heals a friendly character that is the
  target, a living character that cannot be attacked, within 10 m and in sight,
  and the character itself with every other target or with none, such as a
  hostile, a Mob, or a dead character; a heal on the character itself needs
  neither range nor sight. It has a 2 second cast, which holds the attack and
  starts the global cooldown like Fire Bolt's, and the character must stand
  still. At the end of the cast it costs 15 mana, cannot be used again for 10
  seconds, and heals 25 plus 100 percent of Healing Power at once, never more
  than the missing health; it is never critical, dodged, blocked, or reduced.
  Every character in view sees the health restored as a green number with a
  plus sign, such as `+25`, that rises over the healed one like a damage
  number; a heal on full health shows none. Mend never touches the attack: the
  attack target stays, an attack on a hostile goes on after the cast, and no
  attack starts. The healed character's combat stays as it was, and the healer
  enters combat only when another character it heals is in combat. The cast keeps the
  character it heals, also when the target changes; walking, a change of
  equipment, a friend that dies, leaves the view, or can be attacked, and at
  its end a friend out of sight or too little mana cancel it, like Fire Bolt's.
  The caster plays its weapon's attack at the release as a placeholder.

### Ability Bar

- The ability bar at the bottom center, above the experience bar, has ten
  slots, used with the keys 1 to 9 and 0 or with a left click. The bar is
  stored with the character, so it follows the character to every Shard and
  client, and the worker refuses an ability that is not on it with
  `That ability is not on your bar.` A character whose bar was never changed,
  such as a new one, and every development bot have the default bar: every
  ability in id order, Fire Bolt on 1, Heavy Strike on 2, and Mend on 3. The bar
  can be changed at any time, also in combat and while dead, and a change leaves
  the cooldowns as they are; the Abilities window, described below, changes
  it. The slots stay empty until the worker sends the bar after joining.
  Each ability has the same illustration on the bar, in Abilities and under
  the pointer during a drag. If the client lacks the art, it shows the
  ability's initials on a tile in its combat style's color. The key appears
  in bold white with a dark outline. A cooldown darkens the icon with a
  sweep and counts down in large bright digits with a dark outline and one
  decimal below 3 seconds. The global cooldown sweeps without a number, full at
  its start both after an ability and after an attack; missing mana, a missing
  target, and Out of range show before it. Only a slot that can be
  used now is fully bright. One that cannot says why: a dimmed tile with a
  bright blue border without enough mana, a dimmed tile with a bright red border
  without a fitting target or out of range, and a much darker tile for a
  weapon of the wrong style, while dead, or for an ability that the worker
  answered it cannot use yet, until the next join or until the worker uses it.
  Mend's slot never lacks a target: it lands on the character itself, and only
  a friendly target beyond 10 m makes it Out of range. A Mob that walks home
  cannot be attacked, so it is no fitting target for Heavy Strike or Fire Bolt:
  their slots show the red border, and a press neither attacks it nor walks
  toward it, while the worker still answers the use. An empty slot shows only its
  frame, and a used ability flashes its slot without hiding the number. A click
  on a slot while a part of a stack rides the pointer uses nothing, and the part
  stays on the pointer. The bar measures
  the range from the character to the target's body, which can differ from the
  worker's measure by a few centimeters at the edge; the worker decides.
- A press always asks the worker, which answers with the use or the reason. A
  slot that shows Out of range attacks a hostile target instead, which walks
  the character into the weapon's range, and uses the ability once the
  character stands still in range. A press of the same slot meanwhile changes
  nothing. It drops that use when the target changes,
  the character walks elsewhere, another slot is pressed, the character dies,
  or after 5 seconds, which shows `Out of range.` When the attack cannot be
  sent, nothing waits and the line says
  `The ability could not be used right now.` Mend out of range of a friendly
  target walks toward the friend into its 10 m instead, without an attack and
  without changing the target, follows the friend when it moves, and casts
  once the character stands still in range. A friend so far above or below the
  character that no walk brings it within 10 m is not walked to, and the line
  says `The ability could not be used right now.` The same causes drop that use, and
  so does a friend that dies, leaves the view, or can be attacked; a dropped
  use stops the walk where the character stands, but a walk the player ordered
  since goes on. A heal on the character itself never walks. The keys rest
  while a text field holds the keyboard and while the character is dead.
- A refused ability or attack shows its reason on a line above the bars, such as
  `Out of range.`, `Not enough mana.`, `Not ready yet.`, or `You need a melee
  weapon.`, for 2.5 seconds before it fades. A reason without a text of its own
  shows `That did not work.`
- While the character casts, a cast bar centred above that line shows the
  ability's name and the seconds left, with one decimal below 3 seconds, and
  fills in gold over the cast; the slot of the cast wears a gold border. A press
  of any slot during the cast sends nothing and says `You are already casting.`
  A cancelled cast flashes the bar red as it fades and says `Cast cancelled.`
  on the line. While the cast runs the character walks to no target by itself,
  neither for an attack nor for a waiting ability, and stops such a walk; a
  walk the player orders still walks, and cancels the cast.
- Hovering a slot with the mouse shows the ability's tooltip above the cast
  bar's place, never over a slot, a key, the line, or the cast bar, and inside
  the screen: its name, mana
  cost, range, cast time or `Instant`, cooldown, description, and what it deals
  or heals for the character, such as `Deals 17 to 29 damage` for Heavy Strike
  with an Iron Sword. Without the weapon or the stat it needs, the tooltip names
  the formula, such as `Deals 150% of weapon damage + 40% of Melee Power`; a
  weapon of another style, such as a bow for Heavy Strike, counts as no weapon.
  Fire Bolt's tooltip shows its damage with its parts, such as
  `Deals 62 damage (30 + 80% of Magic Power)` with 40 Magic Power.
  Mend's tooltip adds `On yourself or a friendly target` below its range and
  shows its heal with its parts, such as
  `Heals 35 (25 + 100% of Healing Power)` with 10 Healing Power.
- `K` opens the Abilities window at the bottom of the screen, right of the
  center column, so the character, its fights, the bar, its messages, and the
  interaction panel stay in view and a drag to the bar is short. Its bottom
  stands above the rise of a gained `+N XP` label, and it grows upward to where
  the other windows start. It lists every
  ability in id order; for now every character knows them all. A row shows the
  ability's tile as a slot shows it, its name, and its mana cost, cast time or
  `Instant`, and cooldown, such as `12 Mana, 2 s cast, 8 s cooldown` for Fire
  Bolt. Hovering a row with the mouse shows the ability's tooltip beside the
  window, on the side with room, level with the row and never lower than just
  above the cast bar's place, so it covers neither the window, the bar, nor the
  cast bar. The list scrolls when the screen is too short for it. `Escape`, `K`, or
  the close button closes the window, and a click on it brings it to the front.
- The bar changes by drag and drop with the left button. A tile dragged from
  the window onto a slot goes there and replaces what the slot held. While the
  window is open, the bar's slots can be dragged too: a slot dropped on another
  trades places with it, and a slot dropped anywhere that is not a slot
  empties. With the window closed, the slots do not drag, so a fight never
  rearranges the bar by accident. A press and release without moving the
  pointer still uses the slot, and a drag never does. While an ability is
  dragged, its tile follows the pointer, every slot that takes it glows, and
  the slot under the pointer shows a brighter highlight; the slot it left
  fades. No tooltip shows during the drag, and the dragged tile draws over
  everything. `Escape` or a right click puts the ability back and changes
  nothing; that right click reaches nothing under the pointer, so it never
  equips, moves, or sells an item. A slot whose ability the worker changes
  during its drag ends the drag without a change.
  A drop changes the slots only when the worker has stored the new bar. While
  the last change waits for the worker, a drop changes nothing and the line
  above the bar says `Your ability bar is still being saved.`; a change the
  worker refuses shows its reason there, such as
  `That ability cannot go on your bar.`

### Potions And The Action Bar

- A right-click on a carried Minor Healing Potion or Minor Mana Potion in the
  Inventory window drinks it, unless the open Trade tab or the shown Bank tab
  takes the item, as a right-click always did; Shift+right-click still moves
  half the stack. The healing potion restores health and the mana potion
  mana, never more than is missing, in the next combat tick; the heal shows a
  green number like Mend's. The worker spends one potion from the first
  carried stack of its kind, the Permanent Inventory before the Bag, which need
  not be the stack clicked. Both potions share one cooldown, which starts when
  the potion is spent. The amounts and the cooldown are in
  [Abilities](../content/README.md#abilities). A potion works while casting, moving,
  in combat, during the global cooldown, and right after an equipment change,
  and it cancels nothing and changes neither the target nor the attack. The
  line above the bars says why a potion was refused: `That is not ready yet.`,
  `That would have no effect.` on full health or mana, `You are already using
  an item.`, or `You do not carry that item.` The inventory windows never show
  a refused use, and items moved after it stay where they were moved. A
  potion's tooltip adds a `Use:` line with what it restores and a `Cooldown:`
  line, and while the cooldown runs, the time left, such as `Ready in 42 s`,
  counting down. The cooldown is lost at a logout.
- The action bar stands directly above the ability bar: ten more slots of the
  same size, used with `Shift` and the keys 1 to 9 and 0 or with a left click,
  and stored with the character like the ability bar; a new character's is
  empty. It holds potions: a Minor Healing Potion or Minor Mana Potion dragged
  from any inventory window, also the Bank or a corpse, onto a slot puts that
  kind of potion there, and the stack stays where it was. Any other item is
  refused with `That item cannot be placed on the action bar.` in the game
  messages. A slot shows the potion's icon, its key `S1` to `S0`, S for
  `Shift`, and in its bottom right corner how many the character carries in the
  inventory and the equipped Bag, also 0; the Bank does not count. A slot whose
  potion the character carries none of turns grey and dark and keeps the
  potion. A use from the bar is a right-click in the inventory: the worker
  spends one from the first carried stack, and a refusal says why on the line
  above the bars, such as `That is not ready yet.` With none carried the line
  says `You do not carry that item.` and nothing is sent. Both potions sweep
  together with their shared cooldown and count its seconds down in the slot's
  upper right, above the carried count, so the two never touch.
  Hovering a slot with the mouse shows the potion's tooltip above the bars, with
  how many the character carries, which stays and follows the count through a
  use. The keys work while windows are open and rest
  while a text field holds the keyboard and while the character is dead; with
  `Shift` held, a digit never uses the ability bar.
- While an inventory window is open, the action bar's slots can be dragged: a
  slot dropped on another trades places with it, and one dropped anywhere that
  is not a slot empties. The action bar never takes an ability, and the ability
  bar never takes an item or an action bar slot. A drop changes the slots only
  when the worker has stored the new bar; while the last change waits, the line
  above the bars says `Your action bar is still being saved.`, and a change the
  worker refuses shows its reason there.
- The Equipment, Inventory, and storage windows never cover the bars, their
  line, the cast bar, or the rise of a gained `+N XP` label, on any screen
  size and also after the game window changes its size while they are open. A
  window that stands over the bars, such as the storage window on most
  screens, ends above them, and a window beside them at the edge of the screen
  grows down to just above the experience bar's row; what does not fit
  scrolls, such as a full Bank.

### Mobs In The Development Worlds

- Frostwolves have a white ruff, a dark blue mask and turquoise ice crystals
  along their backs. The alpha is larger and darker than the rest of the pack.
- A Frostwolf charges any living character it sees within 8 m. It runs at
  4.5 m/s and bites for 4 to 9 damage every 1.8
  seconds. A wolf hit by a character always fights back. A wolf that is lured more than 30 m
  from where the fight started, or that neither bites nor is hit for 10 seconds,
  turns back home, cannot be damaged on the way, and arrives with full health.
  Wolves walk their patrol path between fights.
- A Frostwolf is level 2, has 50 health, drops a Wolf Pelt and sometimes Bronze
  Arrows, and returns after 30 seconds. The Frostwolf Alpha boss is level 5, has 240
  health, notices characters within 10 m, bites for 7 to 12 every 2.4 seconds,
  drops three Wolf Pelts and sometimes a Copper Ring in a durable corpse, and
  returns after 300 seconds. In Development World 2 five wolves live in the wolf
  woods southwest of the town, and the Frostwolf Alpha stands in its lair; in
  Development World 1 four wolves patrol a pen west of the spawn.
- The Wary Frostwolf is a defensive level 1 wolf with the Frostwolf's model, health,
  bite, and loot. It never attacks first, but a Wary Frostwolf hit by a character
  fights back like a Frostwolf. Three Wary Frostwolves stand in the meadow south of
  the town in Development World 2.
- The level 1 Rabbit in the [meadow](DEVELOPMENT_WORLDS.md#meadow) is passive.
  It ignores nearby players. When attacked it hops away for up to about 6 m,
  then stops. It can still be hit and never strikes back. Each new attack
  can send it fleeing again. It has 24 health and gives no experience or loot.
- The level 2 Reef Crab at the [beach](DEVELOPMENT_WORLDS.md#waterside)
  has 50 health. It waits until attacked, runs sideways at 2.4 m/s and
  alternates a quick pinch with a heavy overhead strike. Each attack deals
  4 to 9 damage every 1.8 seconds. It drops 1 Gold and returns after 30 seconds.
- The dog-sized Scorpion at the [quarry](DEVELOPMENT_WORLDS.md#quarry) is
  aggressive. It has 50 health at level 2, gives chase at 2.4 m/s, and alternates
  a double claw swipe with a sting over its back. Each attack is one normal
  melee hit for 4 to 9 damage every 1.8 seconds. It drops a Bronze Arrow and
  returns after 30 seconds.

The rules behind combat are in [Target-Based Combat](SERVICE_FEATURES.md#target-based-combat)
and [Mob Brains](SERVICE_FEATURES.md#mob-brains).

## Level And Experience

A character gains experience for the Mobs it kills and the quests it turns in,
and levels up when the experience of its level is full. GameService computes
every value by the [progression rules](../content/README.md#progression-rules),
and the client shows what the worker sends; how the server grants it is in
[Service Features](SERVICE_FEATURES.md).

- The experience bar at the bottom centre of the screen shows the level left of
  the bar, such as `Level 12`, the experience gathered inside the level in
  violet, and its numbers right of it, such as `340 / 910 XP`, with thousands
  separators. Outlined labels keep the ground visible behind them.
  At the highest level the bar is full and says `Highest level`. The
  bar shows once the character is in a World and takes no click.
- Every gain, such as a kill or a quest reward, slides the bar to its new value
  in 0.4 seconds, and an outlined `+25 XP` rises above the bar's right end and
  fades out
  over 1.4 seconds; at most four show at once. The state after joining a World
  shows no gain.
- A level-up runs the bar to full and then from empty to the new value. A banner
  in the upper third of the screen says `Level up` over the new level, such as
  `Level 13`, both outlined, for about three seconds, and a burst of bright
  golden motes rises from a ring around the character's feet to about 2.4 m
  within two seconds. The motes rise on another character too
  when it reaches a higher level in view. A level that an admin tool lowered
  shows neither.
- The Equipment window shows the level over the paper doll, and CharacterSelect
  shows it for every character.
- A Mob at or below the highest level that gives the character no experience
  shows its level grey on its nameplate, and every Mob does at the highest
  level.
- Quests that need a level, and equipment that needs one when it is looted from
  a corpse, follow a level-up at once.

## Not Implemented Yet

What the game does not have yet is in the [Status](GAME_DESIGN.md#status) and
[Deferred Features](GAME_DESIGN.md#deferred-features) of Game Design, and the
status of each area of the project in [Project Overview](PROJECT_OVERVIEW.md).
