# Equipment Visuals Design

This document is the source of truth for how characters look and why: what
clothes, armor, hair, and carried equipment are made of, how they fit every body
type, how they hide the body and each other, how loose cloth moves, and how
items show them. How the art is made, with the rules the tools enforce and every
command, is in [Art Pipeline](ART_PIPELINE.md). How the Unity client puts a
character together at runtime is in
[Player Bodies](UNITY_CLIENT_ARCHITECTURE.md#player-bodies), and the equipment
slots and item rules are in
[Equipment](INVENTORY_AND_DEATH_LOOT_DESIGN.md#equipment).

## Status

Implemented:

- The human male and female bodies, with faces and eye colors to choose from,
  and paint layers for underwear, a scar, and tattoos, each kept on a canvas of
  its own and moved to every body by projection.
- Garments made as templates on the garment cage and worn with textures: shirts
  with short and long sleeves, trousers, boots, gloves with five fingers, a robe
  with a skirt and a cloak on the cloth chains, shoulder-length hair with its
  form under headwear, a hood worn up or down, and a nasal helmet. Textures may
  have holes, such as a net shirt or a laced jerkin, and the wool is dyeable.
- Cover masks, pull-in, the faces an outer garment hides of the garments under
  it, and the motion and pair checks that keep skin and inner garments from
  showing through.
- Cloth chains laid in a target pose on every visible body, with springs on the
  bodies largest on the screen.
- Attachments with hold poses and attack clips: a sword, a shield, a two-handed
  greataxe, a staff, and a bow that draws its string and looses its own arrow,
  and gathering tools held only while they are used.
- Items that show their garments in their dye colors and their attachments, and
  a look that is chosen at character creation, stored with the character, and
  sent to every client; development bots are dressed from their ids. No item
  shows the cloak, because no item equips to the `back` slot; the cloak shows in
  the Unity Editor's [Wardrobe](ART_PIPELINE.md#the-wardrobe).

Planned:

- Other playable races as body types of their own; see
  [Future Races And Base Models](#future-races-and-base-models).
- Skin colors, and changing a look in the game, such as a tattoo at an NPC, hair
  at a barber, or a dye at a dyer.
- Soft see-through fabric, such as a veil.
- Shoulder garments, such as pauldrons and mantles, for the `shoulders`
  equipment slot, with a visual slot and layer of their own.
- Cloaks earned through achievements and put on in a window of their own, on
  the cloak garment and its cloth chains; see
  [Game Design](GAME_DESIGN.md#achievements-and-cloaks).
- More hold poses, such as a sword raised or a shield in guard, weapons sheathed
  at the hip or on the back out of combat, and a quiver or a backpack on the
  back.
- Levels of detail with fewer triangles; see [Budgets](#budgets).

## Goals

- Equipment looks like objects with volume, not paint on a body: a shirt does not
  show the abdominal muscles, trousers do not show the buttock cleft, and boots
  do not show toes.
- Clothes keep the figure but not the body's small details: a top follows the
  waist and the small of the back a little, so the body's shape shows, and spans
  the buttock cleft, the spine groove, the navel, and the muscles, so it never
  looks plastered to the skin like a wet shirt.
- Skin shows wherever a garment leaves it open, with everything painted on the
  skin: a crop top shows the belly, a net shirt or a torn sleeve shows the skin
  through its holes, and a tattoo or scar under them shows too.
- Garments over garments never cut through each other, and a garment never
  shows the body through itself, standing, walking, jogging, or dying.
- Long robes, coats, skirts, cloaks, and hoods follow the legs and the body and
  sway, in every clip, without anyone animating the cloth by hand.
- One design fits every body type: a garment is made once and fitted to the
  others by the pipeline, with handmade corrections kept. This holds for future
  races too, such as taller elves and shorter, broader dwarves, and for a base
  model that replaces today's human bodies, with another topology.
- New clothes cost a texture, not a model: standard garment templates per kind,
  such as a short-sleeved top, a long-sleeved shirt, or trousers, end at
  standard lines of the body and are reused with new textures.
- A crowd stays cheap: a character with a full outfit draws with few draw calls
  and costs little CPU per frame.
- Every garment goes through the same review, approval, and export as all other
  art, with automatic checks that catch clipping before a reviewer sees it.

## Decisions

| Question | Choice |
| --- | --- |
| What clothes and armor are made of | A 3D mesh per slot with its own volume and folds, skinned to the shared skeleton, as in The Elder Scrolls Online, Guild Wars 2, and New World. Paint over the skin is kept for what lies on the skin: tattoos, scars, makeup, and dirt. |
| How a garment hides the body | A cover mask per garment and body type over the body's faces, computed by the pipeline from where the garment really covers the body, reading the garment's transparency. Not whole body zones. A garment texture with transparent parts gets masks of its own. |
| How loose cloth moves | A shared skeleton and a deterministic drape for every body in range. The largest bodies on screen add inertia and a small network of cloth constraints. Each garment keeps its authored shape and weights. |
| Hair under headwear | Every hair has a form pressed flat for under headwear; headwear says whether hair is hidden, pressed flat, or shown. |
| Transparent fabric | Sharp holes: lace, net, holes, and torn cloth with alpha clipping. Soft see-through fabric, such as a veil, is planned. |
| Body variety | Fixed body types, the male and female humans now and other races later as bodies of their own. No body sliders. |
| Dyes | A garment texture can carry up to three dye channels that tint its regions, in colors that belong to the item definition. |
| Future races and base models | Every playable humanoid race, such as elves and dwarves, is a fixed body type per sex with its own proportions and its own rig on the shared skeleton. Garments, masks, cloth chains, and clips work for it without changes to the system, also when its body has a topology of its own and when a new base model replaces today's human bodies; see [Future Races And Base Models](#future-races-and-base-models). |
| What garments are fitted to | The garment cage: a sparse net of fixed topology that the pipeline fits to every body, smooth over the body's pits and following its figure. Garments are made and fitted on it, not on the body's own faces, so no garment depends on the topology of a body. |
| How new clothes are made | Garment templates: a garment kind's form, built by the pipeline from a recipe of standard lines on the cage, approved once, and worn with garment textures. A texture is an asset of its own and changes no template. |
| How garments meet | At standard lines with a fixed overlap: a top over the trousers, the trouser legs in the boots, gloves over every sleeve, each layer with its fixed order. |

## Layers Of A Character

Players change how their bodies look by layers that are made separately, as in
World of Warcraft, so a change to one layer leaves the others as they are. From
the inside out:

1. **Body**: the skinned body with its skin, face, and eye materials and the
   [paint layers](ART_PIPELINE.md#paint-layers) on the skin. Body faces that a
   worn garment covers are removed when the character is put together.
2. **Garments**: meshes in visual slots, ordered by layer. Each hides what it
   covers of the body and of the garments below it.
3. **Hair**: a garment of its own slot, in its normal form or pressed flat under
   headwear.
4. **Attachments**: objects on the skeleton's sockets: weapons and shields on
   `Socket_MainHand` and `Socket_OffHand`, and later a quiver or a backpack on
   `Socket_Back`.

Paint layers stay for skin-level detail; everything with volume is a garment.

### The Look On The Skin

A body's look on its skin has five kinds. The face and the eyes are whole images
of their materials, the face and eye variants; the others are paint layers of a
category, drawn in the order of the table, so a tattoo lies over a scar and the
underwear over both.

| Kind | Made as | Shown | Chosen |
| --- | --- | --- | --- |
| Face | A face image, such as `Stubble` and `Clean` for the man and `Blush` and `Freckles` for the woman | Exactly one | In character creation, never changed |
| Eyes | An eye image, such as `Teal` | Exactly one | In character creation, never changed |
| Scar | A `scar` paint layer, layers 100 to 199, such as `Scar` over the brow and down the cheek | At most one | In character creation, never changed |
| Tattoo | A `tattoo` paint layer, layers 200 to 299, such as `Tattoo` or the one-sided `ForearmRunes` | At most one | In character creation, and changed in the game later, such as at an NPC |
| Underwear | An `underwear` paint layer of a visual slot, layers 900 to 999: `Bra` in `body` for the woman, `Briefs` in `legs` for both | Exactly one per slot the body has underwear for, never taken off | In character creation, and changed in the game later |

Underwear is never taken off, but a garment can hide it: a template with
`hidesUnderwear`, such as a top that bares the shoulders or has a deep
neckline, hides the underwear of its own slot while it is drawn, so no bra
strap shows beside it, while the briefs stay, also without trousers. The skin
under the underwear is plain skin without detail. The net shirt does not hide
the bra: it shows through the meshes.

Paint does not depend on the bodies' topology. A paint layer keeps its paint on
a canvas of its own, a copy of the body it is painted on that never changes with
the bodies, and every body gets the paint baked into its own paint UV map when
the layer is synced: exactly through the shared topology where a body has the
canvas's, and through the garment cage and the rigs' landmarks otherwise. The
paint UV map is a second UV map of every body, only for paint, which gives each
side of the body texels of its own, so a tattoo can be one-sided: on the human
bodies, whose skin is not mirrored, it is the skin's own UV map, and a body with
mirrored skin gets one that lays the two sides apart. When a new base model
replaces the bodies, each layer's canvas moves to its new first body and its
paint is checked and touched up there; see
[Paint Layers](ART_PIPELINE.md#paint-layers).

Under the look lies the body model, `Human_Male` or `Human_Female`: exactly one,
chosen in character creation and never changed. One look serves both bodies: a
choice that the shown body lacks, such as the face `Stubble` on the woman or the
bra on the man, is kept but not shown, the body shows its own default there, and
the choice comes back with the body that has it, while the garments, the tattoo,
the scar, and the briefs carry over.

The rule of each kind, with the body model and hair, lives in
`content/characters/appearance.json`, which the server checks every look
against, and in `AppearanceRules` in the client; a Unity test holds both equal.
Changing a look in the game, such as at an NPC or a barber, is planned; until
then the Admin menu (F3) changes any look in Development.

## Garments

### Slots And Layers

A garment has one visual slot and a layer, a number from 0 to 1000 that orders
the garments of a character from the inside out. A body wears one garment per
visual slot: a shirt and a jerkin are both chest pieces and replace each other,
never one over the other. Where garments of different slots meet at a
[standard line](#standard-lines), the layers give the order that
[How Garments Meet](#how-garments-meet) fixes.

| Visual slot | Covers | Typical layers |
| --- | --- | --- |
| `legs` | trousers, skirts, leggings | 100 |
| `feet` | shoes, boots, over the trouser legs | 120 |
| `body` | shirts, tops, jerkins, chest armor, robes, coats | 150 a top, over the trousers; 300 a robe or coat, over the boots |
| `hands` | gloves, gauntlets, over every sleeve | 350 |
| `back` | cloaks, capes | 500 |
| `hair` | hairstyles, beards, over the cloak | 550 |
| `head` | hoods, hats, helmets, masks, over the hair | 600 |

Hair lies over the cloak and falls on its yoke, and headwear lies over the hair,
so `head` is the highest layer.

An item names the garments it shows, so one item may show several garments,
such as a robe with a hood. A garment may also hide whole slots below it, such
as a long robe that hides the `legs` slot. The equipment slots `head`,
`body`, `legs`, `hands`, `feet`, and `back` map to the visual slots of the same
name. `main_hand` and `off_hand` show attachments, the `tool` slot shows its
tool only while it is used, `neck`, `ring_1`, `ring_2`, and `ammunition` show
nothing, `shoulders` shows nothing until shoulder garments exist (planned), and
`bag` will show an attachment, such as a backpack (planned).

One equipment slot holds one item, and a visual slot shows one garment: of two
garments of a slot that a look names, the first in the catalog is worn, and
trying one on takes off the other. When the garments of several items fill one
visual slot, the rule of [Items](#items) picks one. Sleeves are part of a `body`
garment, and gloves sit over them.

### The Garment Cage

The garment cage is the surface that clothes are made on: a sparse net with a
fixed topology of its own, the same on every body, that the pipeline lays around
each body, smooth over the body's pits and following its figure. Garments are
made and fitted on it, so no garment depends on a body's own topology. How the
pipeline builds, fits, and checks it is in
[Garment Cage](ART_PIPELINE.md#garment-cage).

- **Its regions** are `neck`, `trunk`, `arms`, `legs`, `hands`, `feet`, and
  `head`. A region is added when the first garments that need it come; it adds
  vertices and faces after the cage's own and changes none, so every garment
  made before keeps its shape.
- **Its topology** was taken once from the human base body, the faces of the
  neck, trunk, arms, and legs with their rings, and is the cage's own from then
  on: a new base model changes the bodies, not the cage. The cage keeps that
  first shape on a copy of that body's rig, its reference.
- **The hands** are the body's hand faces with five fingers, met at the cage's
  wrist rings, and each face knows the finger or the thumb it belongs to, so a
  glove's finger follows its own finger.
- **The feet** are a net of the cage's own, since a boot never shows the toes:
  rings from the ankle around the heel and forward to the toe tip, with the toes
  and the arch spanned and a flat sole.
- **The head** is a net of the cage's own from the neck to the crown that spans
  the ears, the nose, and the eye sockets smoothly, for hair, hoods, and
  helmets.
- **Fitting it to a body** works for any body of the skeleton, whatever its
  topology:
  1. The reference shape moves with the rig, every bone with its length, so a
     dwarf's shorter arms and an elf's longer legs carry the cage with them.
  2. Every vertex is drawn to the skin of its region.
  3. A ball whose radius is the figure scale rolls over the skin: where it does
     not fit, in a pit narrower than the ball, the cage is lifted until it does,
     so creases such as the one under the bust are softened, while larger forms
     keep the ball touching the skin and are followed.
  4. The rings around the trunk, the neck, the arms, and the legs are drawn taut
     like a band, outward only and in their own plane, as cloth is held taut
     around a body: every groove across a ring is spanned, such as the buttock
     cleft above the hips, the spine groove, the hollow between the shoulder
     blades, the navel, the abdominal muscles, and the cleavage, while the
     figure from top to bottom, the waist, the small of the back, the bust, the
     buttocks, and the shoulders, stays. The cage never webs between an arm and
     the trunk or between the legs: the lift fades in from the borders between
     its regions and from its open ends, a ring of the tension ends at such a
     border, and where an arm stands off the trunk, the border between them lies
     in the fold of the armpit, so the cage runs along the arm on one side of the
     fold and along the chest on the other.
  5. The cage is faired, and no vertex and no face centre lies closer to the
     skin than 1 mm. Nor does the skin come out through a face between its
     corners, where a large face cuts across a curve such as a woman's shoulder,
     so no garment on the cage shows skin through it at rest.

  A body is the mirror image of itself across its middle plane, and its two
  halves face each other in its clefts, the crotch and the buttock cleft. A
  vertex of the neck or the trunk therefore keeps to its side of that plane
  through every step, and one in the plane stays in it: lifted out along its
  normal, a vertex in a cleft would cross to the other half and the cage would
  cut through itself. A mirrored body also gets a mirrored cage: the two sides
  are evened out after every step.

  The hands and the feet are fitted after the rest and keep the wrist and ankle
  rings where the rest left them, so adding them changed nothing of it: a hand
  follows each finger with the gaps between the fingers open, and a foot follows
  the convex outlines of its cross sections, so the toes and the arch are
  spanned and the sole is flat. A hand's net is drawn to the skin as a whole,
  sliding into place in one piece before each vertex takes its place, so it
  also fits a hand whose thumb and fingers stand at other angles than those of
  the body the cage was made from.
- **Its figure scale**, the radius of the ball, is one number of the cage asset:
  60 mm. The reviewer judges it on the cage's review sheet and asks for more or
  less figure. Not every groove has to go: the cage is approved with the lower
  end of the buttock cleft, below the hip line, spanned only in part, also for
  trousers.
- **Corrections** that a person makes on the cage of one body are kept as a
  difference to the fitted shape, like the corrections of a garment, so the next
  fit keeps them.

The cage is an art asset of its own, reviewed and approved like every other. It
has no export, since Unity never needs it, so garments record the content of
the approved cage they were fitted to, and a change of the cage's content needs
new exports of its garments.

### Standard Lines

A standard line is a place where clothes end: a short sleeve, a long sleeve, a
trouser hem, or a top's hem. Each line is a plane across one region of the cage
at a share of a bone's length, at right angles to the bone, or level across the
trunk, which stands upright at rest while its bones lean. A line therefore lies
at the corresponding place on every body: a dwarf's short sleeve ends where it
ends on a dwarf's arm. Moving a line means changing its share. A line of the
neck may also rise toward the sides, by its rise times the square of the
distance to the side, so it curves round the neck: the neckline runs just above
the hollow of the throat, climbs to where the shoulders meet the neck, and runs
round the nape, where the neck's base, the border of the cage's `neck` region,
reaches out over the shoulders.

| Line | Region | Bone and share | Where | Used by |
| --- | --- | --- | --- | --- |
| `CollarStand` | `neck` | `Neck` 0.3 | on the neck, about 3 cm above its base | a stand collar's top |
| `Neckline` | `neck` | `Neck` 0.19, rise 5.3 | round the neck's base: just above the hollow of the throat, up at the sides of the neck where the shoulders meet it, and at the nape | a round neckline: the shirts, the robe, the cloak |
| `CloakNape` | `trunk` | `UpperChest` 0.85 | a few centimeters below the base of the neck at the back | where a cloak's back hangs from |
| `CloakYoke` | `trunk` | `UpperChest` 0.55 | a few centimeters below the collarbones, above the armpits | where a cloak's yoke ends in front |
| `HemCrop` | `trunk` | `Chest` 0.3 | under the bust, above the navel | a crop top's hem |
| `SkirtWaist` | `trunk` | `Spine` 0.16 | just below the navel: 2 to 3 cm on the male, about 1 cm on the female | a robe's or a dress's waist seam, where its skirt starts |
| `Waist` | `trunk` | `Hips` 0.79 | at the hip bones | the trousers' waistband |
| `HemHip` | `trunk` | `Hips` 0.37 | about 5 cm under `Waist`, the overlap | a top's hem, over the trousers |
| `SleeveShort` | `arms` | `UpperArm` 0.6 | over half the upper arm, about 9 cm below the armpit | a short sleeve |
| `SleeveElbow` | `arms` | `LowerArm` 0.05 | just below the elbow | an elbow sleeve |
| `GloveCuff` | `arms` | `LowerArm` 0.65 | on the forearm, about 5 cm toward the elbow from `SleeveLong`, the overlap | a glove's cuff, over the sleeve |
| `SleeveLong` | `arms` | `LowerArm` 0.92 | at the wrist | a long sleeve |
| `LegShorts` | `legs` | `UpperLeg` 0.5 | at half the thigh | shorts |
| `LegKnee` | `legs` | `LowerLeg` 0.1 | below the knee | knee breeches |
| `BootCalf` | `legs` | `LowerLeg` 0.55 | at the calf | a boot's top, over the trouser leg |
| `SkirtHem` | `legs` | `LowerLeg` 0.87 | just above the ankle, 13 to 14 cm above the ground | a long skirt's hem: the robe's, so the shoes show below it |
| `LegAnkle` | `legs` | `LowerLeg` 0.9 | at the ankle | a trouser hem, in the boot |

The lines and their shares are part of the cage asset and are approved with it;
the borders of the cage's regions are lines too, such as the trunk's edge at the
shoulder for a sleeveless top.

### How Garments Meet

The outer garment extends about 50 mm past the inner garment's edge.
Assembly removes the inner faces hidden beyond the outer garment's hide
margin and those over a body face it covers. The overlap is the distance between their lines. The hide
margin reaches as far as a look into the opening does, so it grows with how far
the outer garment's edge stands off what lies under it: a boot's rim, which
stands off the trousers, keeps a wider one than a top's hem, which lies close.
The inner templates have an edge loop at the outer one's line and loops inside
it up to just beyond its largest margin, the trousers one more inside a top,
which holds the top fitted over them closer, so the faces under the outer one go
face by face as far as the margin around them allows and those nearer its edge
stay, so a look under a hem, into a boot,
or into a cuff sees the inner garment. The numbers are in
[What A Template Covers](ART_PIPELINE.md#what-a-template-covers).

The margin leaves some trousers visible through a top at the back of the
hip during the jog. The measured maximum protrusion in millimeters is

| Top | Female body | Male body |
| --- | ---: | ---: |
| Shirt | 1.9 | 0.9 |
| Leather jerkin | 2.2 | 1.1 |
| Net shirt | 2.7 | 1.1 |

The net shirt hides no faces. For the other tops, hiding more faces can
open a hole when the top lifts in the jog or death animation. The female
body also shows skin between the jerkin and waistband during the jog.
Each garment leaves skin near its edge visible. Covering that gap needs
a rule for garments worn together.

| Where | Inner | Outer |
| --- | --- | --- |
| Waist | trousers, to `Waist` | a top, to `HemHip` |
| Wrist | a long sleeve, to `SleeveLong` | a glove, to `GloveCuff` |
| Calf | trousers, to `LegAnkle` | a boot, to `BootCalf` |

Over the overlap, the outer garment lies outside the inner one, which its recipe
says with `over`: its cloth there keeps a small gap outside the real surface of
the templates of lower layers it is worn over, their triangles as the game draws
them, so a later build of an inner template that comes closer breaks the outer
one's rule. Every quad of a template built from a recipe splits across the
diagonal it folds outward across, and a quad and its mirror image across the
middle plane along mirrored diagonals, so cloth folds alike on both sides of the
body and an inner quad never bulges out on one hip where its outer one folds in;
a modeled template keeps the splits its maker gave it. The pipeline's pair check
puts every template on the bodies over every exported template of another visual
slot and a lower layer, such as a shirt over the trousers, at rest and in the
test poses, and follows the inner garment's drawn triangles, those the game
still draws under the outer one: none may lie through it at rest, and the report
names the deepest any comes through at rest and in the test poses. It follows
the faces the outer one hides too, and reports where a look past the outer
garment that reaches one of them, past only what the game draws there, would
end on the background or the inside of the body or of a garment instead of on
the front of the outer garment's cloth behind it. The hidden faces are the ones
the rest rule gives on the first body, one list for every body, and what these
rules hold is this: on every body at rest, no hidden face lies within the hide
margin of an open edge. A hole at rest or in a test pose is reported, not ruled
out, and no check steps a frame of a clip.

**Where motion is judged.** A garment's checks hold its fit at rest and report
the test poses. How it looks in walk, jog, and combat is measured by the
[game views](ART_PIPELINE.md#game-views), dressed bodies drawn as the game draws
them in frames of the clips, against their baseline, and shown on the review
page of [Build The Art](ART_PIPELINE.md#build-the-art), and a new clip
therefore needs no garment exported. This was decided on 2026-11-23 after a
trial over the 560 game views: choosing the hidden faces at rest instead of in
every frame of every clip showed 40 of 7918 pixels of inner garment less and
no new hole, and it takes a clip out of everything a garment and a masked
texture follow. The numbers and the sampling are in
[Garments](ART_PIPELINE.md#garments). Templates of the same slot are never worn
together, so they are not checked against each other.

### Templates

A garment template is the form of a garment kind, without its look: a
short-sleeved top, a long-sleeved shirt, or trousers. There may be several
templates per kind, such as a fitted and a loose shirt. A new item of clothing
is a template and a new [texture](#textures), so it fits every body without new
modeling. What changes the silhouette or needs an edge with thickness is a
template of its own: the length of a sleeve or a hem, a standing collar, a
V-neck, the width. What only opens the surface with sharp edges, such as holes,
net, lace, torn edges, or a laced opening, is the transparency of a texture; an
edge cut by transparency has no thickness. Parts worn on top, such as a belt,
shoulder guards, or a fur collar, are small templates of their own.

The pipeline builds a template from its recipe: the cage regions it covers and
the standard lines where it ends in them, each with the side it keeps, such as
the `trunk` above `HemHip` and the `arms` toward the trunk from `SleeveShort`,
the lines where it only gets an edge loop, such as the trousers at `HemHip` and
at loops above it inside a top up to just beyond its largest hide margin and one
past it, its
[band](#layer-bands), and its ease. A region
without a line is covered whole, and a region that is not listed is left open,
such as the arms of a sleeveless top. The pipeline cuts the cage's faces at the lines, offsets them
into the band, turns every open edge inward by a few millimeters, so a hem shows
the cloth's thickness instead of a paper edge, and unfolds the UVs along seams
where clothes have them; see [Building A Template](ART_PIPELINE.md#building-a-template).
A turned edge is always laid from the cloth it is turned from, inside it and
never under the cage, on every body and at every sync, so it never comes out
through the cloth where the body leans over the hem, and the normals along the
hem's outer edge lean out of the cloth and out of the opening; a turned edge
that leaned back into the garment would light as a bright strip.

The result is the template's version on the first body of its cage, the male;
every other body's version is fitted from it, as
[Fitting Every Body Type](#fitting-every-body-type) describes. A person may
shape the first version by hand, such as folds or a flared hem; the pipeline
keeps that shape as a difference over the cage, so it follows to every body and
survives a refit. A recipe that changes builds the template anew: the handmade
shape is carried over to the new build by projection, each new vertex taking
the difference at its place on the cage, and the textures move to the new UVs by
projection.

Ease is more room where the body folds in motion, at the front and the back of
the lower armholes. The close-fitting templates use none: ease there lets more
skin come through in motion, because the cloth then follows the arm's bones
less. It is meant for templates whose cloth stands off the body.

Unique garments, such as a ceremonial robe, are templates with one texture. A
form that no recipe of lines gives, such as a hairstyle or a helmet, is a
modeled template: its first version is modeled by hand on the first body over
the cage region it covers, and from then on it is bound to the cage, fitted,
checked, approved, exported, and worn with textures like every other template.
A modeled template follows a smooth field of the cage's moves to the other
bodies rather than its nearest face, because hair or a hood stands far off the
cage, where the nearest face changes from one vertex to the next and would
crumple it. The same field moves its first version when the cage changes, and
what of a version then leaves its band is settled back into it, as the fitted
versions of every template are, so a changed cage or a new body needs no hand
on the template. A thin part that stands off the cage and is stiff in the world,
such as the helmet's nasal, would bend in the field; the template names it as a
stiff part, an island of its mesh, and it follows as one piece instead, turned,
scaled, and moved as a whole by what the field does to it, and back into its band
as a whole. A person may shape another body's version by hand, such as the
helmet's nasal over a smaller nose, and the pipeline keeps that shape, a stiff
part's turned and scaled with the cage's later moves; that is the hand a new
body may still want where the straight copy of a stiff part does not suit it.

### Loose Parts

Loose parts, such as the skirt of a robe or the back of a cloak, hang from a
line instead of lying on the cage and take the cloth chains. A recipe names the
trunk line a part hangs from, its side, all around for a skirt or across the
back for a cloak, its chains, and its flare, how much wider it grows toward its
hem. The template's open edge is cut at that line, and rings of cloth hang below
it down to the chains' tips, or to a line of the legs that the recipe names as
the part's hem. The skirt chains reach the ankles, and a skirt that hung that far
would hide the shoes under it, so the robe's skirt ends at `SkirtHem`, just above
the ankle.

On every body the rings follow a scaffold, and the cloth does not follow the
figure under it: every column is stretched like a string from the edge over the
body's convex outline, a margin outside it, to where the body reaches out
farthest, and hangs straight down from there, spanning the hollows. A skirt's
columns lie around the belly, the hips, and the legs 30 mm outside the outline,
so the thighs of a jog stay under it, and below where its chains hang from at
least as far out as they, and flare toward the hem, so it falls from the widest
of the hips and the legs and never narrows. A cloak's columns lie across the
back, 20 mm behind it and a skirt's margin and 10 mm behind the hips and the
legs, so a cloak hangs clear of a skirt from the waist, which bulges over the
hips above its chains, where the game does not lay the cloak over the skirt,
and grow wider toward the hem by the flare. A part across the back may hang high, from the
nape: with a top, the template keeps only its middle that wide, so a cloak's
yoke lies on the trapezius and not on the shoulder muscle, and its back only
above the part's line; with a width, the part fans out to that width by the
first joint of its chains. Both are shares of how far the shoulder joints lie
from the middle, so they fit every body.

A skirt whose edge lies above where its chains hang from, such as one from the
waist, leaves the body evenly over that height: it keeps the edge's gap of 4 mm
at the waist and its margin of 30 mm only at the hip joints, where the thighs
need the room. Cloth that stood off the belly and the hips a few centimeters
below a fitted waist would puff out there like a bell and make a dress of a
robe on any body, so a robe falls in a straight line from the waist to the
widest of the hips and the thighs and straight down from there, wider only by
its flare.

A loose part takes the weights of its chains, two neighbouring chains blended
across, and blends into the weights of the edge it hangs from over its first
ring. A skirt from above where its chains hang from takes the weights of the
skin under it down to there instead, of the belly, the hips, and the top of the
thighs, and the chains' weights only over the last 30 mm above their roots: it
moves with the body there, so a thigh that rises carries the cloth in front of
the hip along, and a chain bone, which turns about its root, does not swing the
cloth above its root inward. Loose parts have no band and cover nothing where
they swing, since they swing off what they hang over; the top of a skirt above
where its chains hang from does not swing and covers the skin under it like the
rest of the garment. The motion and
pair checks follow them with their chains laid as the game lays them, so they
report a leg that comes through a skirt, and their swing is reviewed in
[the Wardrobe](ART_PIPELINE.md#the-wardrobe).

### Textures

A garment texture is the look of a template: its painted image with color,
folds, wear, trim, and stitches in the template's UVs, its dye mask, its
smoothness and metallic, and its transparency. It is an asset of its own with
one review stage, so a new texture never changes the template's file and its
approvals.

- A texture belongs to one template, since the trim at a hem sits where that
  template's hem is.
- A texture with transparent parts, such as a net or a laced V, has a cover
  mask, edges, and pull-in of its own per body, computed by the pipeline with
  the same rules as the template's, because its holes change what the body
  shows, and the skin its holes show is checked like the template's, at rest and
  in the test poses. An opaque texture uses the template's. The
  leather jerkin's V is such a texture: the skin shows between its laces, and
  the cover mask leaves the skin under the V and along its cut edges visible.
- A texture records the template export it was checked against, so a new
  export of the template needs a new export of its textures.
- The template's UVs stay when its bodies, the cage, or the base model change,
  so a texture is never painted again for a new body.

### Cover Masks

Every body exports its editable mesh, its vertices and faces, so the pipeline
computes a garment's masks for each body in that body's own faces. Bodies need
not share a topology: each gets the masks of its own faces. For every body type
a garment fits, the pipeline computes:

- **The cover mask**: one bit per body face, set when the garment covers the
  face. Rays go out from the face in a cone around its normal up to the
  garment's reach, which is the distance from the skin to the cage there and the
  band's reach above it, so rays from the bottom of a spanned pit reach the
  cloth over it. The face is covered when every ray hits the garment where its
  texture is opaque, or the body itself, as in an armpit, and at least one ray
  hits the garment. A ray that leaves through a hole, a crop top's open belly,
  or a transparent part of a lace texture leaves the face visible, with its skin
  and everything painted on it.
- **The skin at the garment's edges is never hidden.** A look into a sleeve,
  under a hem, or into a laced neckline sees farther than the cone of rays, and
  a hidden face there shows as a hole in the body. A face within the edge reach
  of an open edge of the garment, a border of its mesh or a line where its
  texture is cut, stays visible. The edge reach is the band's, 20 mm for
  `tight`, 40 mm for `mid` and `hair`, 80 mm for `outer`, and 120 mm for
  `loose`, about four times the band's gap between skin and cloth, or four times
  the gap at that edge where the cloth spans a pit and hangs farther from the
  skin, up to 120 mm.
- **The underlay**: for every face of the garment, the body face under it, the
  closest body face along the garment's inward normal.
- **The hidden faces**: for every template of a lower layer that can be worn
  under the garment, the faces of it that the garment hides, by the cover rule
  with that template as the surface: every ray of a face's cone meets the
  garment's cloth where its texture is opaque, and the face lies beyond the hide
  margin of every place of the open edges of the cloth and of the lines where its
  texture is cut, a margin that grows with how far the place stands off the
  surface under it, so a look under its hem, into a boot or a cuff, or through a
  hole sees the inner garment. The margins hold on every body at rest; the
  recipes split the inner templates just beyond them on the first body of the
  cage, and the other bodies' versions are fitted from there. Cloth of the inner
  garment that swings is never hidden, since it swings out from under what lies
  over it at rest, so a cloak's back under hair or a hood stays whole. A net
  shirt hides nothing under its holes, swinging cloth hides nothing, and a
  garment that covers nothing hides nothing. The faces the rule gives on the
  first body are the ones every body hides, so these rules hold that no hidden
  face lies within a margin at rest; a look within its cone that shows a hole
  is reported by the pair check, in [How Garments Meet](#how-garments-meet),
  and a hole in walk, jog, or combat shows in the game views. The numbers are in
  [What A Template Covers](ART_PIPELINE.md#what-a-template-covers).
- **The pull-in**: for every body vertex that stays visible but lies closer to
  the garment than its band allows, such as the skin right at a tight collar or
  a sleeve hem, how far to move it inward, at most 3 mm, so it cannot poke
  through the hem. The game draws a face as flat triangles between its corners,
  so the middle of a face can lie closer to the cloth than its corners: there
  the corners move inward by what the middle lacks.
- **In motion**, visible skin under the garment can come through it, at a
  corner of a face or in its middle, so the pipeline follows both in the test
  poses, and the game views measure it in the clips. Skinning blends the bones
  of a fold, such as an armpit, so the gap between skin and cloth closes there
  in motion whatever the weights.
  Such skin lies at an opening that shows it, and hiding it would leave a hole
  there in every pose, so the pipeline reports it instead, and the template's
  shape or weights fix it. A fold also turns the skin along the cloth, so moving
  it inward along its normal does not keep it under. Skin that only passes a
  hem's edge, with no cloth over it, does not come through. Skin that lies
  through the garment already at rest shows in every pose, so that breaks a rule
  instead of being reported; the cage keeps the skin inside it, so a template on
  it has none.
- **Loose parts cover nothing where they swing.** A robe's skirt or a cloak's
  back swings off what it hangs over at rest, and a face hidden under it would
  show as a hole, so the skin and the inner garments under the swinging faces
  of loose parts stay drawn, and the line where the swinging begins counts as
  an open edge of the cloth that does not swing. The faces of a loose part
  above where its chains hang from, such as a skirt from the waist down to the
  hip joints, move with the skin under them and cover it like the cloth that
  lies on the cage.
- **A garment may cover nothing at all.** A template whose manifest says
  `"covers": false` keeps an empty cover mask: it lies on top of the body and
  the garments under it and hides none of them, so it can swing open or be
  animated. The cloak is such a garment. Its pull-in still keeps the skin under
  its edges from poking through.

A mask is the list of the body's faces that the garment covers, by their index
in the body's editable mesh. When the character is put together, every body
face that a worn garment covers is removed, the pull-in vertices move, and every garment face whose underlay face a garment of a
higher layer covers is removed, and so is every face that a worn garment of a
higher layer hides. A shirt over trousers thereby hides the trousers' waist
under its hem, from the hide margin inside it, but keeps their legs, and a floor-length
robe hides the `legs` slot, so trousers under it are not drawn at all.

### Layer Bands

Every garment declares a band: how far from the cage its surface lies. The
pipeline checks every garment vertex and every face centre against its band on
every body type. The cage lies on the skin at the body's high points and over
its pits, so a band measured from it lets cloth span a pit, and cloth that sinks
into a pit leaves its band.

Clothes lie as close to the body as they can, without air between them and the
skin: a recipe builds a `tight` template 2 mm from the cage, which itself lies on
the skin at the body's high points.

| Band | Distance from the cage | For |
| --- | --- | --- |
| `tight` | 0 to 8 mm | shirts, a jerkin, trousers, leggings, gloves |
| `mid` | 5 to 25 mm | boots, padded armor |
| `outer` | 10 to 60 mm | plate armor, a coat's upper body, helmets |
| `loose` | from 10 mm, no limit | skirts, robes, cloaks, hoods |
| `hair` | from 2 mm, no limit | hairstyles |

The lower bound is measured straight to the cage, the upper bound along the
normal of the cage's nearest face, as the recipes build the cloth: in front of a
sharp edge of the cage, such as the nose, the distance along a face's normal
falls far short of the true one and would call a helmet's nasal too close.

A garment of a higher layer lies in an outer band, so an inner garment never
reaches through an outer one where the outer one does not hide it. Where
garments overlap at a meeting line, the outer one keeps outside the inner one's
real surface, as [How Garments Meet](#how-garments-meet) says.

### Transparent Fabric

A garment texture may have an alpha channel. The garment shader clips at alpha
0.5, which draws lace, net, holes, and torn edges sharp and without sorting
problems, and the cover mask reads the same alpha. Soft see-through fabric, such
as a veil, needs dithered transparency and comes when a garment needs it.

### Dye Channels

A garment texture may carry a dye mask, an image whose red, green, and blue
channels mark up to three regions that a dye color tints, such as cloth, trim,
and leather. The garment shader multiplies the painted color by the dye color as
far as the region's channel reaches, so a dyeable region is painted in a light,
neutral color with its folds and wear, and the dye gives it its hue. Every
dyeable region's middle tone lies at the same level, 0.7 in linear values, so
one dye color gives the same cloth on every garment. A dyeable texture names the
natural color of each channel, which its undyed garment wears, so an existing
texture becomes dyeable without being painted again; see
[Dyeable Textures](ART_PIPELINE.md#dyeable-textures). The wool of the cloak, the
robe, and the hood is dyeable, one channel each, with the cloak's bronze clasps
left undyed. The dye colors belong to the item definition: a Blue Wool Robe is
an item of its own; see [Items](#items).

## Fitting Every Body Type

A template is made once, on the first body of its cage, the male human. The
pipeline fits it to every other body of the cage, also those of
[future races](#future-races-and-base-models):

- **Shape**: every garment vertex is bound to the closest point of the first
  body's cage, as a face, barycentric coordinates, and an offset along the
  cage's normal and tangents, and placed at the same point and offset of the
  other body's cage. A template is bound to every region of the cage but the
  hands and the feet that it does not cover, so a sleeve's or a trouser leg's
  hem follows its limb and not the hand or the foot beyond it. Every body's cage
  has the same faces, so this needs nothing of the bodies' own topology. The
  first version keeps its binding to the cage too, so when the first body or its
  cage changes, the first version follows. A vertex or a face centre of the cloth
  that leaves the garment's band moves back into it, and then the turned edges
  are laid again from the fitted cloth. A modeled template moves with a smooth
  field of the cage's moves instead, its stiff parts as one piece; see
  [Templates](#templates). Garments stay out of the body's armpits
  and crotch by the same rule as they do on the first body.
- **Corrections**: where the fitted shape needs a hand, a person shapes it on the
  other body's version. The pipeline keeps the correction as a difference over
  the cage, so the next fit keeps it. A turned edge is not corrected by hand: it
  follows the corrected cloth.
- **Weights**: a garment vertex takes the skin weights of the nearest skin of
  the body part its cage face lies on, the region and side of the cage, and on a
  hand the finger or thumb with the palm, not smoothed, so it moves like the
  skin it covers: a sleeve's inside at the armpit takes the arm's weights, not
  the trunk's next to it. Smoothed weights let the skin under a short sleeve
  come through farther, 20 instead of 7 mm, and weights from a ray inward along
  the cage's normal or from the bottom of a spanned pit gave no less skin
  through the cloth than the nearest skin. Loose parts take the cloth chains
  instead. At the crotch the cloth follows the skin's rule instead of the skin
  nearest to it: a rebuilt body holds its crotch with the pelvis when the legs
  move, while cloth that spans the crotch, such as trousers between the legs,
  lies centimeters below that skin, nearest to the inner thighs, and a leg that
  swung it along pressed it up into the held skin, which then showed through it
  in the jog. So the fixed cloth in a band under, behind, and just in front of
  the crotch takes the thighs' share of its weights to the pelvis by its
  distance across the body from the middle, with the skin's own distances, and
  the share it moves fades smoothly over whole faces of the cloth, so its large
  faces between the legs never turn inside out; the numbers are in
  [Building A Template](ART_PIPELINE.md#building-a-template). The price is
  skin the garment covers, which the game removes: the thighs now slide under
  the held cloth and come farther through it in the review sheet's poses, where
  the body is drawn whole. Weights painted by hand on the first version are
  kept, and the other versions copy them, because every version of a garment
  has the same topology;
  rules in the recipe are preferred to painted weights, since they carry over to
  new bodies by themselves. A turned edge takes the weights of the cloth it is
  turned from, also painted ones, so its fold moves with the cloth in every pose.

## Future Races And Base Models

The system treats a race as more body types, so adding elves or dwarves adds
bodies, not code:

- **Its own body.** A new race starts as a copy of a human body and is reshaped
  in Blender, taller and slender for an elf, shorter and broader for a dwarf,
  longer ears and all. Keeping the human topology gives it the exact move of the
  paint layers; a body of its own topology gets them through the cage, and
  garments, cover masks, and underlays are fitted on the cage and computed in
  each body's own faces either way. What a shape cannot give, such as tusks or
  horns, is a separate mesh in the body's file.
- **Its own rig.** The rig places the same `Humanoid` bones from the race's own
  model, so a dwarf's legs and arms are shorter and an elf's longer, and the
  cloth chains are placed from the model too: a dwarf's skirt chains end at a
  dwarf's ankles.
- **Clips.** The library clips play on every race through Unity's Humanoid
  retargeting, which scales them to the body. The walk and jog play at a rate
  from the race's own stride length, so the feet stay planted on short and long
  legs. A race that should move differently, such as a heavier dwarf gait, gets
  clips of its own in a library keyed on its rig, chosen per body type by an
  override of the controller.
- **Garments.** The new body joins the cage's bodies. The cage is fitted to it
  and reviewed, and every template of the cage gets a version for it, fitted
  from the first body's version through the cage, with corrections where it
  needs them. Masks and the clipping checks run per body type, so a template is
  exported for a race only when it passes on that race. Its textures keep their
  images; a texture with transparent parts is checked and exported again, which
  computes its masks for the new body, and an opaque one is exported again
  against the new template export.
- **Paint.** Every paint layer that lists the new body moves to it from its
  canvas, exactly when the body keeps the canvas's topology and through the cage
  and the landmarks otherwise, and is reviewed and exported for it.
- **Race features.** Headwear says per body type whether ears show or are
  covered, so an elf's hood is corrected around long ears or lets them through.
  Hair, such as a dwarf's beard, is a hair garment like any other.
- **Budgets and the game** are the same for every race. Equipment shows on every
  body type that has a version of its garments; the tools report a garment that
  lacks a version for a playable body type.

A new base model that replaces today's human bodies, with another topology, is
handled the same way: the new bodies join the cage, the cage is fitted to them,
the templates are fitted and their masks computed anew, and the textures are
exported again, with new masks where they have transparent parts: a texture
keeps its image where its template keeps its faces and UVs, and moves to the new
UVs where the template was built again. Each paint layer's canvas moves to the new first body through the cage,
its paint is checked and touched up there, and the other bodies of the new
model's topology get the exact move. A better cage of another topology is a new
cage asset. Templates with a recipe of lines are built again from it, keeping
their handmade shape by projection onto the new cage, and their textures move to
the new UVs by correspondence: a texture's preview follows the cage and then the
template's edges, and every texel takes the paint of the nearest point of the
moved preview; see
[Garment Textures](ART_PIPELINE.md#garment-textures). A modeled template keeps its mesh, its UVs, and its
painted weights: when the cage is fitted to a new first body, its first version
moves with the smooth field of the cage's moves there, which reads the same
vertices of the cage before and after, what then leaves its band is settled back
into it, and its stiff parts follow as one piece, so its textures stay as they
are.

The tooling for the first new race is planned: making a body type from a human
body, the human base tools working for every body of the race, and adding the
body to the cage.

## Cloth Chains

### Skeleton

The `Humanoid` skeleton has standard chains of bones for loose cloth: eight
skirt chains of four bones around the hips, for skirts, robes, coat tails, and
tabards; five cloak chains of five bones across the back, for cloaks and capes;
and a hood chain of two bones behind the head, for the back and tip of a hood.
[Skeletons](ART_PIPELINE.md#skeletons) lists them. They are not Unity Humanoid
bones, so Humanoid clips never move them, and the body is not weighted to them.

The rig places them from each body: the skirt chains on a ring at the hips that
hangs to that body's ankles, the cloak chains from its shoulder blades down its
back to the middle of its calves, halfway from the knees to the ankles, and the
hood chain behind its head. The cloth profiles give lengths as shares of the
chains, so the same cloth behaves alike on a dwarf and an elf. Adding chains
changes the rig, so the bodies and the animation libraries are approved again
once; their clips do not change.

### Runtime Solver

After the Animator poses the body and the camera moves, the client lays out the
cloth bones before drawing the body. The **target pose** depends only on the
current pose, rig, and garments. A character in the crowd, a character
returning to view, and an offline art check start from the same shape.
Characters with **springs** add motion between frames. The rig, attachments,
garment meshes, and server state are independent of this choice.

The target pose lives in `ClothPose` in the `Mmorpg.Client.Cloth` assembly.

- **Cloak**. For each of the five strips, project the leg capsule ends onto
  its hanging plane. The largest required slope sets the bend after slack.
  A leg farther across the back has less leverage, as does a foot beyond the
  hem. Distribute this bend down the strip with the cubic curve
  `8t²(1 - t)` sampled at segment midpoints. The shoulders stay close to
  the back and the hem turns down again. No joint copies the shin angle.
  The shin's departure from its bind direction ramps in the response using
  `heelLiftDot`. At rest the garment keeps its authored shape.
- **Skirt**. A separate curve spreads heel clearance from waist to hem.
  The rear corners leave room around the boot. The side seams and rear
  corners widen with the stance. The front and sides follow each thigh
  and shin according to the outward push beyond profile slack. Contact
  eases into full support between 0.5 and 1.5 times `followReach`. The
  squared, side-weighted pressures still decide which leg leads when
  both press hard. This keeps the front moving through the handover.
- **Knee bend**. The centre and both front corners follow part of the
  shin swing and return under the knee as both shins recede. The forward
  bend between thigh and shin is spread over all four segments in the
  plane of the hips' forward and vertical axes. The two middle segments
  turn toward one another while the waist lifts and the hem turns back.
  The lap blend and collision pass follow this adjustment.
- **Deep folds**. When both thighs rise forward together, the front panel
  turns over the lap. The side seam gathers at the hip and opens out
  lower down, leaving more room for a passing hand. As the thigh rolls
  outward the gather releases and the edge lifts near the waistband.
  Above the knees the clearance direction turns upward.
  The visible swing of a body wearing a skirt fades toward the supported
  pose while the spring state keeps advancing. The blend depends on the
  legs, so it works for sitting and falling without clip names or a timer.
- **Swing out of the body**. Each bone, from the root, swings outward in
  the plane of its direction and the way its chain faces, by the smallest angle
  that leaves its samples outside what its kind collides with: a skirt the trunk
  and the legs, a cloak the arms too, a hood the trunk. A bone's samples are its
  end, its middle, and the cloth toward each neighbouring chain: half way to
  where the neighbour hangs as it follows the legs, at the end and at the middle
  of the quad between them, moved with the bone as if the neighbour swung alike,
  so two neighbours that clear the cloth between them each swing only as far as
  it needs, and every chain is laid on its own. At the open edges of a cloak the
  cloth lies as far beyond the outer chain as toward its inner neighbour. The
  samples approximate the garment surface. The checks cannot rule out every
  intersection between samples or with the visible mesh. A sample's angle
  is advanced in steps that never pass where it first leaves a capsule, its
  depth over 1.5 times the farthest it moves per radian, eight times, and a last
  secant step, so it never slips past a narrow gap. The angle is taken in the
  share the swing moves the sample straight out of the capsule where it leaves,
  so a capsule the swing would only slide along does not fling the chain, and
  less and less toward the largest swing of 165 degrees. The cloth starts to
  give way when a capsule comes within 20 mm of it and lies on it once the
  capsule is as far into it, so its motion starts and ends without a jolt. An
  arm only lifts a cloak's cloth out as far as it comes into it, saturating at
  8 cm: farther, the arm comes through the edge rather than throw the chain.
- **Collision**: capsules on the thighs, shins, feet, upper arms, forearms,
  hips, spine, chest, neck, and head. Around the trunk a capsule's radius is the
  middle distance of the body's vertices that its bone moves most along its
  segment, in each of 16 directions around the bone from the body's front toward
  its right, with narrow grooves filled, so a torso that is deep in front of the
  spine and shallow behind it keeps a cloak on its back, and the groove along
  the spine does not catch the cloth; a round capsule of the chest's width would
  stand out 12 cm behind the back and push a cloak out in the middle of it. The
  limbs are about round and move under the cloth, which slides around them, so
  their capsules are round and reach out to 90 percent of their vertices, so the
  calf, the heel, and the back of the upper arm do not stand out of them; an
  arm's are the vertices along its segment, so the shoulder does not widen it. A
  chain need not lie in its cloth: when a garment goes on, the client measures
  from its model how far its cloth reaches beyond and within each particle of
  its chains (see Layers), and a sample keeps from a capsule the margin its
  cloth keeps, the profile's margin and how far the cloth lies within it, but no
  more than it has in the bind pose less the 20 mm band, so a body in its bind
  pose wears its garments exactly as they were made and approved, and nothing
  gives way there. A cloak will also clear a backpack or a quiver on
  `Socket_Back`.
- **Layers**: a cloak worn over a robe lies over its skirt. The vertices that a
  chain's bones move most lie at places along the chain, such as the rings of a
  skirt, and each particle takes the farthest out and in between the places on
  either side of it. The skirt chains are laid first; their particles moved out
  by the skirt cloth's reach, joined in triangles to the next chain around, are
  the skirt's outer side. Half the maximum rear hem reach contributes to
  the cloak's initial bend. When the hips face down, the cloak curves
  towards the calves, less when a skirt lies underneath. This bend starts
  below the shoulders and precedes collision checks. A layer ray skips panels outside its height
  interval in the hip frame, including a tolerance at shared edges.
  A cloak's end and middle samples keep outside the skirt by
  a gap of 10 mm and by how far the cloak's own cloth lies within them, seen
  from the hips' own upright axis, so the layers hold also when the body lies
  down. A ray along the seam of two triangles crosses both, so a cloak chain
  right behind a skirt chain never slips between them. The art pipeline's pair
  check lays both garments' chains the same way, at rest too, and a robe that
  lies through the cloak at rest breaks a rule.
- **Springs**: `ClothSprings` gives every particle of a chain a place and a
  speed in the frame of its anchor bone, the hips for a skirt, the upper chest
  for a cloak, and the head for a hood, and springs it toward where the target
  pose lays it, at a fixed 90 Hz whatever the frame rate, at most four steps a
  frame, so a longer frame plays slower rather than throw the cloth. Each step
  takes the bones and the target between the last frame and this one, and what
  is shown lies between the last two steps. The anchor's motion in the world is
  filtered over about 25 ms, its acceleration again, and reaches the cloth as
  forces of inertia that change no faster than the limits allow: 20 m/s², 540
  degrees a second, and 60 rad/s², smoothly across the steps of a frame. Below
  the limits the cloth lags, swings, and sways as with real inertia, and above
  them it feels only the limit: a stop from a jog swings the hem with the whole
  stop, spread over a quarter of a second, and a spin of an attack at 1440
  degrees a second flares the cloth only as a spin at the limit does. Gravity
  counts only as far as the anchor leans away from the bind pose, damping counts
  against the anchor, not the air, and the anchor's speed leans the cloth back
  as a wind, the more the farther it hangs from the anchor, up to a cap.
  Each chain computes these shared forces once per step. A turn also opens
  the skirt and cloak outward. Use the hem's target offset perpendicular
  to the anchor's upright axis, multiplied by four times the square of
  the filtered angular speed around that axis. Cap this extra acceleration
  at 100 m/s² and scale it by the square of the fraction down the chain.
  This is an artistic response to turning. Its radius comes from the
  target so the swing cannot amplify itself. The hood has no such lift.
  Two passes of extended position-based dynamics (XPBD) resist changes
  in panel width, both diagonals, and the distance across each pair of
  bones. The respective compliances are 0.0007, 0.002, and 0.001 m/N.
  Each constraint compares with the current target length, keeping room
  for the knees. Anchors are pinned. The other particles have unit mass.
  Each multiplier accumulates across the passes of one fixed step.
  The twist limit around the anchor's upright axis is 18 degrees for a
  skirt and 6 degrees for a cloak. Twist toward a neighbour stays within
  0.45 of the angle to its target. The solver holds the bones to their
  lengths, limits the cone around each target direction, and caps particle
  speed at 8 m/s against the anchor. Last, the
  body pushes the cloth out: the target pose is a floor, and no bone of the
  springs lies nearer the body than the target pose, the way its chain faces,
  because springs that lagged behind it let the legs through a cloak between
  its samples. So the legs and the body decide where the cloth is, and the
  springs only swing it out and to the side. A cloak over a robe is kept outside
  the robe's swinging skirt in every step, so its pushes add up over the steps.
  Such a push takes the speed into the body out of the cloth, slides it with a
  friction of 0.3, and gives it at most 0.3 m/s, so a sudden push moves the
  cloth without flinging it. The springs' own steps collide only to keep a
  cloak out of the skirt.
  For display, the skirt and cloak spread each link's change from its
  target vector over its neighbours. Each keeps half and takes a quarter
  from each neighbour, repeating the end link at a boundary. Rebuild
  the chain from its pin at the target link lengths before the knee,
  sleeve and collision checks. This smooths a sharp crease in the swing,
  preserves the folds over the body and leaves the next step unchanged.
  For the three front skirt chains, the forward
  reach of the target knee controls how much of the swing is visible.
  A raised knee holds the two links next to it closer to the target
  than the waist and hem. At each free edge of the cloak, the nearest
  arm capsule to either of the first two free joints limits the swing
  at those links. They follow their target at a gap of 55 mm or less,
  returning smoothly to full swing at 145 mm. Both gaps scale with
  the body. The links below translate with the upper ones while keeping
  their directions. Both adjustments affect only the visible pose
  before the outward limit and collision. The simulated points and
  velocities continue freely. The full swing is laid with the target pose's
  collision as the body stands this frame, without the contact band and
  the arms, which lift a cloak by a share of how far they come into it rather
  than out of it, and every sample may lie as deep in a collider as it lies in
  the target pose. When switching detail, each bone turns between its target
  and this resolved swing. Fading before collision could make a raised heel
  push a partly faded chain farther out than either endpoint. A skirt joint
  can still cross a leg on the arc between two clear positions. During the
  fade the solver projects the joint away from the leg by the depth beyond
  the deeper endpoint and restores the bone length. The correction affects
  only the displayed pose. The contact band and an arm's lift are not idempotent, so collision fed back into the
  springs would push the cloth on and on. A chain with a broken value starts
  again on its target, and a body whose cloth lay within 1 mm of its target for
  half a second sleeps on it until a step would move it farther.
- **Jumps**: a frame in which the body or an anchor moves more than 2 m, faster
  than 20 m/s, or turns more than 150 degrees is a jump, and so is any frame the
  game tells the solver of: the local player's hard corrections and teleports,
  and every time a remote player or a Mob is presented from a new start or a
  restarted clock. The cloth is carried along: the anchors take their new place
  without it reaching their filters, and last frame's bones move with the body's
  own jump, so the steps see the clips move and not the jump.
- **Profiles**: a garment names a cloth profile, `robe`, `cloak`, or `hood`, with
  its margin and slack, which the target pose reads, and its springs in SI
  units, from the chain's root to its tip:

  | Profile | Margin, slack | Hz root, tip | Damping root, tip | Cone root, tip | Twist | Wind per m/s, at most |
  | --- | --- | --- | --- | --- | --- | --- |
  | Robe | 15 mm, 0.1 | 6, 3.3 | 0.68, 0.52 | 35, 60 degrees | 18 degrees | 4, 20 m/s² |
  | Cloak | 20 mm, 0.05 | 4.8, 3 | 0.68, 0.54 | 40, 55 degrees | 6 degrees | 18, 90 m/s² |
  | Hood | 10 mm, none | 6, 6 | 0.7, 0.7 | 20, 20 degrees | none | 0.3, 2 m/s² |

  The robe keeps 15 mm of clearance so the back of the skirt clears the
  shins on a jog and settles after a turn. Limiting the cloak to 6 degrees
  keeps the robe under it in fast spins. The spin tests sample both bodies
  every frame at 60 Hz.

  The shoulders and waist follow first. Both hems respond more slowly
  and catch more air as the body moves. The cloak trails farther than
  the skirt so it can clear the heels. Every profile feels gravity in
  full. Tune them in [The Wardrobe](ART_PIPELINE.md#the-wardrobe).
- **Level of detail and jobs**: one `ClothWorld` holds every dressed body in
  play in fixed blocks, and `ClothChainScheduler` steps it once a frame from the
  player camera, after it moved, and from every other enabled view, such as the
  Equipment window's character preview; a body counts as seen by the camera it
  looks largest in. Three Burst jobs run on the worker threads: one
  reads every body's bones, one lays every body in view in its target pose and
  swings its springs, a body a job, and one turns the chain bones. Every remote
  player is a root of its World scene, so the transform jobs take the players
  side by side. A body whose cube of 4 m around it lies outside the camera's
  view moves nothing; beyond 60 m the chains rest without a fade, and a body
  already at rest writes nothing. Of the bodies in view within 60 m, the largest
  on the screen have springs, about 48 of them, a robe and a cloak counting two,
  and a body that has them keeps them against one up to a quarter larger, so no
  body flickers between the levels; every other body shows its target pose. The
  springs fade in over 0.3 s, always from the target, and out over 0.3 s; a body
  out of view or at rest starts again from the target when it has springs again.
  The scheduler captures each camera's projection once per frame. A max-heap
  of visible candidates gives the next largest body until the budget runs
  out, preserving registration order for ties. A cheaper garment can still
  take a remaining slot after a two-unit body no longer fits.

The solver is presentation only. It runs the same for the local player, other
players, and bots. Its state stays on the client. See
[Measuring The Cloth](#measuring-the-cloth) for the cost at different crowd sizes.

### Target Pose And Parity

`ClothPose` works on plain data, and the art pipeline lays the same target pose
in Python, step by step, from the same constants, the `cloth` section of
`art/Skeletons/Humanoid.json`, so the review sheets, the review files, and the
checks of garments show the cloth as every visible body in the game shows it.
Cases captured from the client keep the two within 0.01 mm of each other in CI;
see [Cloth Parity](ART_PIPELINE.md#cloth-parity). The Blender checks of `Robe`
and `Cloak` lay the target pose at rest and in the test poses, and both meet
every rule; how the cloth looks in the frames of the clips is measured by the
[game views](ART_PIPELINE.md#game-views).

### Measuring The Cloth

`ClothStressMotion` lists the motions loose cloth is measured and reviewed in:
Idle, Walk, Jog, Death and DeathForward, and stress motions that move and turn the root over
them, with no clip of their own. They are spins of 720, 1440, and 2880 degrees a
second with a stop, turns of 90 and 180 degrees at the simulation's 720 degrees
a second while jogging, a jog with a stop, a zig-zag of sharp corners, the
zig-zag as a remote body shows it at 15 snapshots a second, a jog in jittery
frame times between 1/240 and 1/20 s, a teleport, a hard correction of 3 m, and
a turn of 180 degrees at once. `ClothMotionMeter` measures every frame:

- how many of the body's leg and arm vertices come through the loose cloth, and
  how far: a vertex comes through when the cloth crosses the way to it from the
  bone it hangs on;
- how many of a robe's loose cloth come through a cloak over it, seen from the
  hips' upright axis;
- how much the chains jerk, the third difference of their particles in the frame
  of the bone they hang from, as RMS over the steady phases;
- how far a spin flares the chains' tips out, and how long they take to settle
  after a stop or a spin, which counts the cloth settled when its swing on the
  target changes no faster than 10 cm/s beyond how fast the target itself moves;
- whether the skirt's hem keeps its winding without crossing itself in
  the plane perpendicular to the hips' upright axis. A kneeling body can
  carry the entire hem behind the hips while keeping that order.
- how far the frame of a jump moves the chains in the frame of their bone;
- how often the legs push a cloak's lower half in steady motion.

`MMORPG > Tools > Art Pipeline > Measure Cloth` runs every motion on both bodies
in the robe, the cloak, and both, and steps a zig-zag at 1/30, 1/60, and 1/144 s
and in jittery frames against the same at 1/240 s, playing the clips and with the
body's pose held, into `artifacts/cloth-measurements.md`, which Git ignores.
Each run starts the clips and the chains again, so runs compare. The Wardrobe
shows the same measures while it plays.

#### Motion comparison

On 2026-12-17 the Wardrobe ran each body with the robe, cloak, and both at
60 Hz. The comparison used the same motions and the same camera offset on
`37825b5f` and the new solver. This check measured meshes **every frame**,
including the transition into the clip. The Measure Cloth menu normally
samples the meshes every third frame. A depth of zero means no vertex
crossed the meter's 2 mm tolerance. The probe tests the body and loose
garment meshes. Inspect the dressed character separately for boots, skin
masks, hands and sleeves.

| Measurement | Before | After |
| --- | ---: | ---: |
| Jog, cloak alone, maximum bend at the second joint of the centre strip | 66.2° | 12.5° |
| Jog, both garments, maximum bend at the same joint | 64.1° | 14.9° |
| Jog, both garments, largest one-frame change of that angle | 23.9° | 4.8° |
| Jog, male robe, pose only, maximum leg depth | 61.3 mm | 0 mm |
| Jog, both garments, male, springs, jerk RMS | 7,688 m/s³ | 3,832 m/s³ |
| Jog, both garments, female, springs, jerk RMS | 7,177 m/s³ | 3,925 m/s³ |
| Death, both garments, maximum leg depth | 115.6 mm | 0 mm |
| Death, both garments, maximum robe depth through cloak | 48.4 mm | 0 mm |

The angles cover the last 299 of 359 jog frames. Maxima span both bodies
and both detail modes unless labelled. The old male robe showed the foot
in 17 of 359 frames at pose detail. All 359 jog frames now cleared the
legs and the inner garment in all six body and outfit pairs at both
levels. With both garments, Walk, Jog stop jog, Turn 180, Network 15 Hz
and Death also had zero measured leg and layer depth and no reversed
skirt seams. Arms can still cross the cloth. The largest arm depth in
those runs was 47.6 mm on the male body in Network 15 Hz. The probe can
count vertices the final character hides.

The Blender baseline counts pixels from fixed cameras, including the
head and upper body. Across 560 views the sum of skin and inner garment
pixels changed from 3,030 to 2,991. Of those views 45 improved and 22 had
one to eight additional pixels. In those 22 views all remaining through
pixels were in the first 221 rows of the 768-pixel image. This is separate
from the moving mesh probe.

#### Crowd timing

`MMORPG > Tools > Art Pipeline > Benchmark Cloth` times `ClothWorld.Step`
outside Play Mode, including job scheduling, bone reads, simulation and
writes. The preview alternates the two bodies, staggers the jog cycles
and dresses every solver in both garments. The first 24 bodies get springs
under the 48-unit budget. All others use the target pose. Each size gets
60 warm-up frames and 180 measured frames at a fixed 60 Hz. The timings
exclude animation, culling, rendering, network traffic and initial setup.
They cannot predict overall game frame time.

The values below are medians of three runs of the same benchmark per
version on the same machine in the Editor on 2026-12-17. Each pair is
p50 and p95 in milliseconds.

| Bodies | Before | After |
| ---: | ---: | ---: |
| 100 | 1.274 / 1.607 | 1.097 / 1.349 |
| 200 | 2.118 / 2.608 | 1.852 / 2.193 |
| 400 | 4.044 / 4.552 | 3.641 / 4.192 |

`ClothSpringTests` also compares a zig-zag and a spin across different
frame rates with the pose held, isolating the simulation from differences
in Animator sampling.

#### Garment geometry comparison

The December 2026 mesh pass starts at `f438f1c9`, with the solver above
already in place. The cloak grew from 892 to 1,168 triangles per body
and the robe from 2,980 to 3,524. Both use the same chains and detail
budget as before. Matched Wardrobe captures use the same dye, lighting,
camera and clip time for each pair, at rest and on jog steps 93, 100
and 109 at 60 Hz. The cloak now has long folds below the shoulders and
raised corners. The skirt draws in at the back and creases between the
knees. A high knee can still produce an angular outline in profile.

The crowd test above was repeated on both versions. Each pair below
gives the median p50 and median p95 across three runs on the same
machine. The solver code is unchanged and the small differences include
run-to-run noise.

| Jogging bodies | Original meshes (ms) | Shaped meshes (ms) |
| ---: | ---: | ---: |
| 100 | 1.156 / 1.489 | 1.169 / 1.521 |
| 200 | 1.970 / 2.323 | 2.037 / 2.453 |
| 400 | 3.726 / 4.308 | 3.881 / 4.493 |

The benchmark also measures CPU skinning of one combined character
wearing the robe, cloak and leather boots. Each of three runs warms up
for 45 steps of Jog and measures 180 steps at 60 Hz. A sample is the
mean cost of ten calls to `SkinnedMeshRenderer.BakeMesh` into a reused
mesh for the same pose. The table gives medians across the runs. This
forces CPU skinning and excludes animation and drawing. It cannot
predict GPU cost or frame rate.

| Body | Triangles before / after | Original p50 / p95 (µs) | Shaped p50 / p95 (µs) |
| --- | ---: | ---: | ---: |
| Female | 15,204 / 16,032 | 74.1 / 183.1 | 79.2 / 182.6 |
| Male | 15,146 / 15,966 | 73.9 / 178.5 | 78.2 / 172.4 |

In 7,436 frames with both garments, neither leg nor layer depth
exceeded the 2 mm tolerance and no skirt seam reversed. The test
covered both bodies, both detail levels and every frame of Jog, Walk,
Jog stop jog, Turn 180, Network 15 Hz and Death. With springs in Jog,
jerk RMS moved from 3,925 to 3,907 m/s³ on the female body and from
3,832 to 4,052 m/s³ on the male body.

Across 560 Blender views, skin and inner garment pixels rose from
2,991 to 3,005. The robe alone went from 17 to 12, the cloak over the
robe from 608 to 605, and the cloak over the two shirts from 974 to
996. Of these views, 29 improved and 41 showed one to six extra pixels.
In the latter views the remaining marks were at the shoulders and neck,
including one head close-up. Full-body framing follows the silhouette.
Raised arms can still bring the torso layers into contact.

#### Knee and hip motion

On 2026-12-18 the Wardrobe replayed the same clips at 60 Hz with the
shaped garments from `6cfdbb17` before and after the knee change. The
meshes, bone counts, profiles and spring budget are unchanged. The table
covers both bodies with the robe and cloak. Angles use the last 299 of
359 frames per clip and include both detail levels unless specified.

| Wardrobe measurement | Previous | Rounded knee |
| --- | ---: | ---: |
| Jog, largest bend at the centre knee | 95.2° | 62.4° |
| Jog, largest one-frame change of that bend | 20.2° | 13.9° |
| Jog, largest bend one joint above the knee across the three front strips | 53.2° | 36.3° |
| Walk, largest bend at the centre knee | 50.1° | 28.8° |
| Jog, female, springs, jerk RMS | 3,907 m/s³ | 3,862 m/s³ |
| Jog, male, springs, jerk RMS | 4,052 m/s³ | 3,816 m/s³ |

Spreading the bend increases motion at adjacent joints. In Jog the
largest bend above the knee on the centre strip alone went from 11.7°
to 31.4°. The profile still shows individual segments at high lift.
`ClothStressMotionTests` checks the lift, hip and knee angles and
one-frame knee changes on all three front strips.

The moving mesh probe checked every frame of Walk, Jog, Jog stop jog,
Turn 180, Network 15 Hz and Death, in the robe alone and under the
cloak, on both bodies at both detail levels. Across 14,872 frames no
leg or layer penetration exceeded 2 mm and no skirt seam reversed.
In the crouch in Death, the first left side joint stayed closer to the
hip as the opposite thigh opened. The wrist clears more of the cloth,
though fingers can still pass inside the skirt. The leg and layer
measurements do not cover the hands.

Across 560 Blender views, skin and inner garment pixels went from
3,005 to 2,999. Six views improved. Four gained one to three pixels
in the top 134 rows of the 768-pixel image.

The crowd benchmark ran three times per version in the same Editor.
The table reports the medians of the three p50 and p95 measurements
for the cloth step alone. At 400 bodies the p50 ranged from 3.536 to
3.689 ms before and 3.347 to 3.489 ms after.

| Jogging bodies | Previous p50 / p95 (ms) | Rounded knee p50 / p95 (ms) |
| ---: | ---: | ---: |
| 100 | 1.104 / 1.285 | 1.116 / 1.304 |
| 200 | 1.885 / 2.246 | 1.809 / 2.214 |
| 400 | 3.588 / 4.287 | 3.449 / 4.149 |

The separate combined-character CPU bake measured 77.2 / 88.9 µs
before and 76.1 / 155.2 µs after on the female body, and 77.6 / 177.4
µs before and 76.4 / 87.5 µs after on the male body. The p95 varied
substantially across runs on both bodies. These samples do not
establish a change in rendering performance.

#### Hands and sleeves in the fall

On 2026-12-18 we compared the shared human clips with `7154266f`.
The hands used to start inside the skirt. As the body folded, the
right forearm and then the left fingers cut through it. Pulling the
side seam in further would have taken space away from the thigh.

In that earlier version of `Death` the upper arms opened at different times. The right
hand clears the thigh first, then the left passes the lap as the
torso rolls. The correction fades before the landing. The arms hang
slightly wider in `Idle`, and the running arm swings wider beside
the hip in `Jog`. These rotations are part of the shared clips, so
they also show without a robe. The wrist and finger keys, weapon and
tool clips, geometry and skeleton are unchanged.

`ClothMotionMeter.ArmIntersections()` is an opt-in Editor measurement.
It bakes the combined renderer and tests the triangles influenced
primarily by the forearms and their descendants, including sleeves,
gloves and fingers. It checks the edges of both surfaces against the
other surface in the loose cloth's grid. The result is a flag per
arm, independent of the 2 mm depth tolerance. It counts crossings
of the surfaces. It cannot detect a fully enclosed disconnected
surface, coplanar contact or a crossing between sampled frames.

The Wardrobe replayed that version of the four-second Death stress motion at 60 Hz
on each body with both detail levels, boots and the robe, with and
without each of the cloak and gloves. Every run included the idle
lead-in. A frame counts once if either arm crosses the loose cloth.

| Frames with a crossing | Previous | Revised |
| --- | ---: | ---: |
| Female, each 240-frame run | 58 | 0 |
| Male, each 240-frame run | 54 | 0 |
| Crouch only, frames 42 to 85 across 16 runs | 376 / 704 | 0 / 704 |
| Entire motion across 16 runs | 896 / 3,840 | 0 / 3,840 |

The new hand check also found 83 frames where the swinging cloak
crossed a sleeve in Turn 180 and Network 15 Hz after the clip edits.
The edge adjustment cleared those frames. Across 14,872 frames of
Walk, Jog, Jog stop jog, Turn 180, Network 15 Hz and Death, on both
bodies at both detail levels with the robe alone or under the cloak,
there were no arm crossings, reversed seams or leg or layer depths
above 2 mm in the revised version.

Across the original 560 Blender views, skin and inner garment
pixels moved from 2,999 to 3,019. Thirteen views improved. The
21 increases were in the top 190 rows of the 768-pixel image,
near the head and shoulders. The 32 added views of the folding
lap are separate. All eight with a robe showed zero skin or inner
garment pixels. The open net shirt shows skin at the waist.

The performance runs used the same Unity Editor at 60 Hz with no
mesh probe. These are medians of three runs of p50 / p95. The first
three rows use `Benchmark Cloth` with both garments, 60 warm-up
frames and 180 measured frames. The last two time one complete
`WardrobePreview.Step`, including animation, movement and cloth,
with springs, cloak, robe, boots and gloves. Each run warmed up
with two falls and timed frames 43 to 82 of ten more falls.

| CPU measurement | Previous p50 / p95 | Revised p50 / p95 |
| --- | ---: | ---: |
| 100 jogging bodies, cloth only (ms) | 1.132 / 1.385 | 1.174 / 1.421 |
| 200 jogging bodies, cloth only (ms) | 1.830 / 2.235 | 1.950 / 2.389 |
| 400 jogging bodies, cloth only (ms) | 3.617 / 4.333 | 3.663 / 4.264 |
| Falling, female (µs) | 310.7 / 429.8 | 315.9 / 520.8 |
| Falling, male (µs) | 306.7 / 425.3 | 306.8 / 516.0 |

The tail of the fall timings grew, with a large spread between runs.
On the female body, p95 ranged from 408.4 to 533.9 µs before and
464.7 to 782.6 µs after. The isolated CPU bake in µs changed from
76.4 / 99.6 to 82.0 / 205.5 on the female body and from 78.0 / 96.0
to 77.7 / 175.9 on the male body at the same vertex and triangle
counts. These timings do not measure GPU cost or frame rate.

#### Light folds and recovery

On 2026-12-18 we compared the Wardrobe with `c01b98b6`. Both versions
played the same motions on both bodies at 60 Hz with springs. The
camera followed at (0, 0.3, -3.2) m. These are measurements of moving
cloth. The authored meshes, clips and distant pose stayed the same.

| Motion and measurement | Previous | Revised |
| --- | ---: | ---: |
| Spin 720, skirt alone, peak flare | 41-45 mm | 79-84 mm |
| Spin 720, cloak alone, peak flare | 55 mm | 108-113 mm |
| Spin 720, both, peak flare | 57-60 mm | 112-121 mm |
| Spin 720, both, time to settle | 400-417 ms | 317-333 ms |
| Jog stop jog, skirt alone, time to settle | 483-517 ms | 417-433 ms |
| Jog stop jog, cloak alone, time to settle | 317-350 ms | 300-367 ms |
| Jog stop jog, both, time to settle | 433-467 ms | 417-450 ms |
| Turn 180, both, largest change per frame at the cloak centre | 4.0-4.2° | 2.7-2.9° |

Flare is the largest increase in tip radius around the hips from
the first frame. The bend is the angle between the second and third
links, measured after one second. In the matched rear and side views
the cloak lifted away from the boot and the folds opened near the hem.
The cloak alone took one frame longer to settle on the female body.
The skirt responded sooner on both bodies.

With the pose frozen, the largest RMS tip deviation from the 240 Hz
reference was 6.6 mm across both bodies wearing both garments in
Zig-zag, Spin 1440 and Jog stop jog at 30, 60 and 144 Hz and with
irregular frames.

The moving mesh check sampled Walk, Jog, Jog stop jog, Turn 180,
Network 15 Hz, Death, Spin 720 and Spin 2880 on both bodies with
the robe, the cloak and both, with springs. Across 15,102 frames
the meter detected no arm crossings, reversed seams or leg or layer
depths greater than 2 mm.

#### CPU comparison for the lighter motion

We timed the old and revised solver in separate worlds in the same
Editor. The two ran the same animation and camera conditions and
swapped order every frame. The temporary comparison used the original
solve job, spring code and profiles from `c01b98b6` for the first
world. The table gives the median of three runs of p50 / p95.

| Editor CPU measurement | Previous p50 / p95 | Revised p50 / p95 |
| --- | ---: | ---: |
| 100 jogging bodies, cloth only (ms) | 1.128 / 1.332 | 1.139 / 1.364 |
| 200 jogging bodies, cloth only (ms) | 1.832 / 2.329 | 1.824 / 2.361 |
| 400 jogging bodies, cloth only (ms) | 3.405 / 4.222 | 3.379 / 4.234 |
| Stopping, female (µs) | 378.0 / 672.7 | 386.7 / 772.6 |
| Stopping, male (µs) | 395.7 / 473.0 | 408.9 / 512.5 |

The crowd followed `Benchmark Cloth`, with 60 warm-up and 180
measured frames per run at each size and the normal spring budget.
The single body wore both garments, boots and gloves. This time
includes the full `WardrobePreview.Step` with animation and springs.
Each run warmed up with two stops and measured frames 101 through
180 of five more at 60 Hz. No mesh inspection ran during timing.

Separate runs of the standard benchmark had suggested a larger
difference at 400 bodies (2.920 to 3.517 ms median). The paired
measurements put the change inside the run-to-run spread at all
three crowd sizes. Single-body medians increased consistently. The
female p95 varied from 556 to 962 µs before and 463 to 950 µs after.
These are Editor CPU measurements only.

## Hair And Headwear

Hair is a garment of its own visual slot, `hair`, with a shape key
`UnderHeadwear`, the hair pressed flat to fit under hoods and helmets, made by
hand like the hair itself. Headwear says what happens to the hair: `hide` for a
closed helmet, `compress` for a hood or a hat, so the fringe and the neck hair
show under it, and `show` for a circlet or a hood down. Headwear covers the scalp
like any garment covers the body. A hood that can be up or down is two garments
of the same item. A hairstyle is a modeled template of the `hair` slot with its
textures, made on the head region of the cage.

The pipeline fits the pressed form to every body like the hair itself and checks
every template worn over hair against the form the hair takes under it. Unity
takes the pressed form in full when it puts a character together under headwear
that compresses the hair, so it costs nothing per frame.

The first hairstyle, `ShoulderHair`, is straight and thick in stylized locks
with a middle parting and a short fringe, covers the ears, and ends where it
lands on the shoulders; `DarkBrownHair` paints it dark brown with lighter
strands. The gugel `HoodUp` covers the head and the pressed hair with an opening
for the face and a short collar over the neck and the shoulders that ends above
the cloak's clasps, over the cloak. It has no point at the back, so it hangs on
no chain and the hood chains stay unused. `HoodDown` is the same hood pushed
back: its collar stays around the neck with its top rolled over into a turned
band, and the hood lies folded on the upper back over the cloak and the hair as
it is. A helmet is a modeled garment weighted to the head, not a rigid
attachment, and so will a mask be: `NasalHelm` is a pointed spangenhelm of iron
plates held by four riveted bands under a round cap, with a riveted brow band, a
leather lining that shows below the iron, and a nasal riveted to the brow band
that bends forward over the nose's root; it sits above the ears and compresses
the hair.

## Attachments

Weapons, shields, quivers, and backpacks are models on the skeleton's sockets.
A model's root object `Grip` marks where it is held, and the socket's position
and turn on each body type place it. A static model follows the hands and the
back without weights; a model with moving parts of its own, such as a bow's
limbs and string, is skinned to a skeleton of its own below `Grip`.

- **The model is the socket's**: an attachment is an art asset of its own with
  its socket in `asset.json`, modeled in the socket's axes around `Grip`; see
  [Attachments](ART_PIPELINE.md#attachments). The sockets stay as the rig places
  them, since a socket that moved would change the rig every garment, the cage,
  and the clips are fitted to; an item that needs another place carries it in
  its own model.
- **One renderer**: the body combines an attachment into its one mesh like a
  garment, every vertex weighted fully to the socket bone, so a crowd of armed
  bodies costs no renderer more, and a corpse is baked with what it still holds.
  A skinned attachment, such as the Training Shortbow, keeps its own bones: the
  body holds a copy of the model's bones below the socket, as they stand below
  the model's root, binds the combined mesh to them, and lets go of them when it
  puts the attachment away. A body holds one model of a skeleton. The body's
  bounds leave room for the hand to swing with it.
- **The hand closes**: the clip `Grip` closes the fingers around a handle of
  29 mm on the socket. `HumanLocomotion.controller` plays it on the layers
  `MainHandGrip` and `OffHandGrip`, each masked to one hand's fingers, and the
  body turns a layer on while that hand's socket holds an attachment, over every
  other clip, also `Death`.
- **One per socket**: an item shows its attachment only in the equipment slot of
  its socket, `main_hand` on `Socket_MainHand` and `off_hand` on
  `Socket_OffHand`, so a body holds one attachment per socket. A weapon in the
  main hand that the left hand holds, such as a bow, shows on `Socket_OffHand`;
  its item blocks the off hand, so no other item claims that socket. A
  one-handed weapon that may also be wielded in the off hand, such as the Iron
  Sword, has a second entry in the appearance catalog, `IronSwordOffHand`, the
  same model and clips on `Socket_OffHand`, so a body with a sword in each hand
  shows both, also two of the same sword. A main-hand weapon without such an
  entry shows nothing in the off hand.
- **A shield lies along the forearm**: the Heater Shield hangs from a handle in
  the fist and a strap around the forearm, so it hangs outward at the side with
  its point down in the gaits, and will face forward once a clip raises the arm
  in guard (planned). A round shield with a centre grip would lie flat under a
  hanging hand until such a clip exists.

Sheathed weapons are planned.

### Weapon Poses And Attack Clips

A weapon may name how its arm holds it and what its body does when it attacks:

- **A hold pose**: a staff held along the fist's axis from a hanging arm would
  point straight ahead at hip height, so the Oak Staff names the hold clip
  `HoldStaff`. The clip bends the right elbow so the forearm points forward with
  the thumb up, and the staff stands upright beside the right hip, its crystal
  leaning in toward the head and its foot out to the side, at least 31 mm from
  the thighs in every frame of `Walk` and `Jog` on both bodies.
  `HumanLocomotion.controller` plays a hold clip on the layer `MainHandHold`,
  masked to the right arm, at full weight over the locomotion clips while the
  main hand holds the weapon and the body lives and uses no tool, so the arm
  keeps the pose while the legs walk and jog.
- **An attack clip**: the staff names `Cast`, which the body plays once whenever
  its attack starts: a short wind-up, a thrust that tips the crystal about 30
  degrees toward the target while the open left hand points at it, and the way
  back to the hold pose, 0.9 s in all, striking 0.15 s in. The layer `Action`
  plays it over the hold pose, fading in over 0.06 s and out over 0.15 s. The
  fingers stay closed by `MainHandGrip`.
- **A launch point**: the staff names where its bolt leaves, the crystal 70 cm
  along the shaft in the socket's axes, as the thrust carries the crystal
  forward, and the bolt lands at the server's impact tick.
- **Timed to the release**: the server releases an attack when its weapon
  family's windup ends, so a blow lands, an arrow leaves, and an attack can be
  cancelled before it does; see
  [Target-Based Combat](SERVICE_FEATURES.md#target-based-combat). Each weapon
  with an attack clip names `attackRelease`, the seconds into the clip when its
  blow lands or its arrow or bolt leaves, equal to its family's windup. Every
  client starts the attacker's clip from the `AttackStarted` event, so the clip
  comes to its release as the batch of the release arrives: from its start,
  later for a longer windup, or further in when the event comes late, but never
  past the release. `AttackCancelled` ends the clip with its fade, and a body
  that starts to move during the clip ends it too; a body that still moves as
  the clip begins, such as one that just came into reach, keeps it.
- **Facing the target**: the character's facing is part of its movement, which
  turns only while it walks, so a body that stands and attacks turns itself to
  face its target, at 720 degrees per second, while its attack clip plays and
  for 1.5 s after it, so attacks in a row do not turn it back and forth; it faces
  its character's way again once it moves. The archer aims at its mark this way,
  on every client, from the target that `AttackStarted` names.
- **The whole body**: the archer's and the one-handed attacks move the whole
  body, the feet too. The layer `Action` is masked to the root, the spine, head,
  both legs, and both arms without the fingers, so the clip's steps, the turn and
  shift of its hips, and its arms play together. Without the root in the mask,
  Unity takes the hips from the lower layers, and the archer's turned stance
  would aim 40 degrees off the target.
- **The Iron Sword** names `SwordSlash`: a cock, a step in with the left foot
  into the cut, a follow-through, and the way back, 1.0 s, striking 0.35 s in.
  It has no hold clip; the arm hangs with the sword.
- **One-handed weapons** without a clip of their own, a melee weapon in one main
  hand, strike with `OneHandStrike`: a cock, a step into the blow, and the way
  back, 1.07 s, striking 0.4 s in.
- **The off hand strikes mirrored**: a body that wields a melee weapon in each
  hand attacks with each hand in turn, and the combat event names the hand; see
  [Dual Wield](GAME_DESIGN.md#dual-wield). An attack of the off hand plays
  the off-hand weapon's clip, such as `SwordSlash`, or `OneHandStrike` for one
  without a clip, mirrored, so the left hand strikes as the right does and the
  step goes with the other foot. The rig is Humanoid, so the Animator mirrors
  the clip: the bool parameter `MirrorAction` mirrors the states `SwordSlash`
  and `OneHandStrike` on `Action`, and the body sets it as each attack clip
  starts to show, false for the main hand. No clip of its own is needed. A
  shield in the off hand makes no attack, and an attack of the off hand for a
  body that shows no weapon there plays nothing.
- **The Iron Greataxe** names `HoldGreataxe`. The right hand rests just
  forward of the hip with the wrist in line with the forearm. The left arm
  follows locomotion. In `GreataxeSwing` the character shifts weight,
  steps forward with the left foot, turns through the swing and recovers over
  1.33 s, striking 0.6 s in. Both hands stay on the haft throughout the clip.
  Each wrist turns independently. The [off-hand correction](UNITY_CLIENT_ARCHITECTURE.md#player-bodies)
  keeps the contact point when the animation plays on another body.
- **The Training Shortbow** is held in the left hand: its item is a main-hand
  weapon that blocks the off hand, and its attachment's socket is `off_hand`. It
  names `HoldBow`, the left arm holding it down and forward, which the layer
  `OffHandHold`, masked to the left arm, plays like `MainHandHold`, and
  `BowShot`, 1.6 s: the archer's stance, with the hips turning 40 degrees, the
  left foot pivoting, and the right foot stepping back, the right hand on the
  string at 0.27 s, full draw to the jaw by 0.63 s, the loose at 0.8 s, and a
  follow-through.
- **The bow draws**: the bow is skinned to the `Bow` skeleton, a riser, two bones
  for each limb, a bone for each straight half of the string, and the nock. Its
  clip `Draw` bends the limbs from brace to full draw, which its content holds as
  the limbs' rotations at the clip's end, and its draw length,
  0.62 m, says how far behind the arrow pass the nock comes at full draw. After
  the Animator, the drawing hand takes the string where it rests, the nock
  follows the hand's socket, the limbs bend by how far the string comes back,
  and each half of the string turns from its tip to the nock and stretches to
  reach it. The fingers of the drawing hand close on the string with
  `MainHandGrip` while they hold it. On the loose the string springs back to
  brace. Clips are keyed on the male body, so the drawing arm reaches for the
  resting string and then draws it along the arrow's line, from the bow straight
  back, by the same arm solver; a body with shorter arms draws less far.
- **The arrow is its own**: the Bronze Arrow is the arrow of every weapon that
  shoots arrows, not part of the bow. While the drawing hand holds the string an
  arrow lies on it, its nock at the string and its point through the arrow pass,
  and when the attack releases that arrow flies on from there to the target,
  where it lands at the server's impact tick. The archer may move while it
  flies.
- **Everyone sees it.** Every client plays the attack of the body that started
  it, from the `AttackStarted`, `AttackReleased`, and `AttackCancelled` events
  that name the attacker.

### Tools In Use

A tool is shown only while its character uses it: the Mining Pickaxe and the
Woodcutting Axe, the attachments of the Starter Pickaxe and the Woodcutting Axe
in the Tool slot, are held while the character gathers and put away when it
stops, and everyone sees it.

- **A tool is an attachment with a use clip**: it names the clip of its socket's
  animation library that the body plays meanwhile, `Mine` for the pickaxe and
  `Chop` for the axe, and, for a tool held with both hands, the point of the
  model where the other hand holds it, 33 cm down the haft from the right fist
  on the leather wrap near the butt. That hand's socket is turned half around
  the haft from the right hand's, so both thumbs point toward the head and both
  hands' knuckles toward the stroke.
- **It takes both hands.** A tool in use stands in for every attachment in the
  hands, so a sword and a shield are put away while their character gathers and
  come back when it stops. Only an item of the Tool slot is a tool; the Unity
  tests hold every tool item to it.
- **The swing.** `Mine` strikes the pickaxe down in front of the body at about
  knee height, lifts it over the right shoulder with its head behind the
  shoulder, and strikes again, and `Chop` lifts the axe over the right shoulder
  and hews diagonally down to the left at waist height, each 1.5 s, so two
  strokes fall in each 3 s gathering cycle, without matching the yield. Both
  keep every arm inside the humanoid muscle ranges and turn the torso, bend the
  knees, and look at the stroke. A body plays the clip while it stands and
  lives, and walking stops the swing at once, before the server's stop arrives.
- **The other hand holds the haft on every body.** The clips are keyed on the
  male body and retargeted to the female's other proportions, which moves her
  other hand by up to about 8 cm. After the Animator posed a body, its other
  hand is pinned on the tool's grip point with two-bone IK, and its collar bone
  turns forward by up to 15 degrees where the haft passes beyond the arm's
  reach; see [Player Bodies](UNITY_CLIENT_ARCHITECTURE.md#player-bodies).
- **Everyone sees it.** The worker marks a gathering player as using its Tool
  slot, and the player's appearance carries the definition of the item there as
  `ToolInUse` while it does; see
  [Character Appearance](REALTIME_PROTOCOL.md#character-appearance). The Tool
  slot stays out of the visible equipment, so others see a tool only in use. The
  local body takes the tool from its own gathering state at once.

## Items

Items show their garments and attachments:

- **An item names its garments** in the client's item presentation, by the
  names of their garment textures, such as `WoolRobe` on `Robe`, which name a
  template and its texture together, with the colors of their dye channels, or
  none for the textures' natural colors. The presentation is the client's, next
  to the item's icon and name; the server knows only the definition ids. Every
  item of an equipment slot that has a visual slot of its name, `head`, `body`,
  `legs`, `hands`, `feet`, and `back`, shows garments, and no other item does.
  The Unity tests hold every item to this, and every garment it names to every
  body. How the presentation is authored is in
  [Item Catalog Authoring](../content/items/README.md#unity-editor-workflow).
- **Dye colors belong to the definition**: a Blue Wool Robe and a Red Wool Robe
  are items of their own on the same garment. Dyeing an item in the game, such
  as at a dyer, would put colors on each item, and the look would take them from
  there instead (planned).
- **One garment per visual slot**: of two items whose garments fill one visual
  slot, the garment of the item in the equipment slot of the visual slot's name
  wins, such as a helmet in `head` over a robe's hood, and otherwise the item
  earlier in the equipment's order.
- **The hood is its own item**, the Wool Hood in `head`, that can be lowered: an
  item may name lowered garments, which it shows while its wearer has lowered
  it, such as `WoolHoodDown` for `WoolHoodUp`. The player lowers and raises the
  hood with a button in the inventory, and the server keeps the choice with the
  character's look.
- **Hair is part of the look**, not an item: a garment of the `hair` slot or
  none, chosen in character creation and changed in the game later, such as at
  a barber. Every other garment comes from the equipment.
- **An item names its attachment** in the presentation the same way, by the
  name of its attachment asset, such as `IronSword`; see
  [Attachments](#attachments). Every equipment slot of such an item is the
  attachment's socket, which the Unity tests hold every item to. A Tool slot
  item names a tool instead; see [Tools In Use](#tools-in-use).

The clothing and armor of the item catalog show garments this way, the wool set
also in blue and in red, and the weapons and the shield show attachments. The
Wool Cloak, Blue Wool Cloak, and Red Wool Cloak equip to no slot and show no
garment, since cloaks will be achievement rewards.

### The Look On The Server

Every client sees a character as the server stores it:

- **Content names what a look can be.** `content/characters/appearance.json`
  lists the kinds of a look, `face`, `eyes`, `scar`, `tattoo`, `underwear`, and
  `hair`, each with its rule, the body models, the default first, with the
  options each offers per kind and visual slot, the first of each its default,
  and the equipment slots whose items other players see. Options are named as
  the bodies' appearance catalogs name them; a Unity test holds the content to
  both catalogs and to `AppearanceRules`. How the file is loaded and validated
  is in [Character Appearance](../content/README.md#character-appearance).
- **GameService stores the look with the character**: the body model, the
  choices, and whether the headwear is lowered, in the Characters module's
  `character_appearances`; see
  [Table Ownership](GAME_SERVICE_MODULES.md#table-ownership). Character creation
  chooses the body model and the look and checks them strictly against what the
  body model offers; a character created without a look gets the default look of
  the default body model. GameService refuses to start when the content no
  longer offers what a stored look names, as it does for the item catalog.
- **One look serves every body.** A stored choice that the body model lacks is
  kept, as [The Look On The Skin](#the-look-on-the-skin) says, so a body change
  in Development keeps the rest of the look.
- **The worker sends the look to every client**: the join ticket carries the
  look, every spawn of a player carries its body model, choices, the items of
  its visible equipment slots in content order, and its headwear, and a change
  of equipment, a lowered or raised headwear, the tool it starts or stops using,
  or in Development another body model or look sends the new look to everyone
  who sees the player and to the player itself; see
  [Character Appearance](REALTIME_PROTOCOL.md#character-appearance).
- **The player lowers and raises the hood** through the worker, which asks
  GameService to store it. Only a GameService in the Development environment
  changes a body model or look in the game, for the Admin menu (F3); character
  creation chooses them otherwise.
- **Development bots** have no stored look and no items: the worker gives each a
  body model, a look, and an outfit of catalog items picked from its character id
  by a stable hash, so a crowd shows every body, face, and garment that an item
  shows, and each bot keeps its own; no bot wears a cloak. The outfit is only shown. The visible slots include `main_hand`
  and `off_hand`, so bots hold weapons and shields too, and an item stays out of
  a slot that an item of an earlier slot blocks, such as a shield beside a
  two-handed bow.
- **A dying body keeps its clothes** until its character respawns, though its
  items already lie in its corpse. A player corpse shows the dead character's
  body model and look, with its headwear, wearing the items still in the
  corpse's equipment section, so a looted robe leaves the corpse.

## Putting A Character Together In Unity

A character's look is its body type, its face, eyes, and paint, the garments per
visual slot, each a template with its texture and dye colors, its hair, and its
attachments. When the look changes, such as when equipment changes, the client
puts the character together again, never per frame:

- It leaves out the body faces that the worn garments cover, with the masks of
  their textures where a texture has its own, and moves the pull-in vertices
  inward.
- It leaves out the garment faces whose underlay a garment of a higher layer
  covers, the garment faces that a worn garment of a higher layer hides, and
  every slot a worn garment hides.
- It draws the hair in its normal or pressed form, or leaves it out under
  headwear that hides it.
- It joins the body, the garments, and the attachments into one skinned mesh on
  the character's skeleton, with the cloth chains, and one submesh per material.
  Materials are shared copies keyed by their texture, dye colors, and paint
  layers, and every character with the same look shares one mesh, so characters
  that look alike batch.

If a crowd needs fewer draw calls than one per material, garment textures move
into texture arrays that one garment material reads (planned). Unity imports a
model's triangles in an order of its own, so the body faces are found again by
position: every body exports its editable mesh next to its model, and the
appearance catalog maps every triangle of the body's parts and of each garment
to the face it comes from, and the faces a garment hides of a garment under it to
that garment's triangles, when the catalog is written in the Editor; see
[Unity Import Rules](ART_PIPELINE.md#unity-import-rules). How the client does
all this is in [Player Bodies](UNITY_CLIENT_ARCHITECTURE.md#player-bodies).

The catalog holds what these rules need as data and names the content, each
garment's model and material, each attachment's model and clips, and the images
of the options and paint layers, by address, so a client holds the content of
the looks in view, plus a few seconds of grace, and nothing else, however many
garments the game has. A character is shown only once the content of its whole
look is loaded, never in its underwear and never half dressed: a player that
comes into view appears when its look is loaded, a character whose look changes
keeps the old look until the new one is loaded and put together, the World shows
once the local character's look is loaded, and a corpse shows the body as it
died. A piece whose content cannot be loaded is left out rather than keeping the
character from showing. How the content loads is in
[Body Content](UNITY_CLIENT_ARCHITECTURE.md#body-content).

## Budgets

| Slot | Triangles per body type |
| --- | --- |
| `head` | 1,500 |
| `body` | 3,000; a robe or coat 4,000 |
| `legs` | 2,000 |
| `hands` | 2,000 |
| `feet` | 1,500 |
| `back` | 1,500 |
| `hair` | 2,500 |

A template's manifest may name another budget where its form needs it, such as
the nasal helmet's 2,500. A character in a full outfit draws fewer triangles
near the camera than its body and its garments have together, because the
covered body faces are gone: gloves with five fingers hide the body's hands, and
boots hide its feet. The approval and the export of an asset print its
triangles, `(triangles=<n>)`. Levels of detail
at half and a quarter of the triangles come with the first crowd measurement
that needs them.

## Open Questions

None at the moment. Planned work is listed under [Status](#status).
