# Realtime Protocol

The realtime protocol is the binary contract between SimulationWorker and the
Unity client over LiteNetLib. Its single source is the local Unity package
`src/Shared/GameProtocol`: Unity compiles it as the `Mmorpg.GameProtocol`
assembly, and `src/Shared/DotNet/GameProtocol` compiles the same files for the
backend, the tools, and the tests.

The current protocol version is `protocol.version` in
`src/Shared/GameProtocol/Schema~/realtime-protocol.json`, compiled into
`RealtimeProtocol.Version`. The generator prints it, and SimulationWorker logs it
when its transport starts listening. Each peer uses one supported wire
version, as [Versioning](#versioning) describes.

For a protocol change, start with [versioning](#versioning), the
[schema and generator](#schema-and-generator) and [golden tests](#golden-tests).
For a packet, look up its [descriptor](#message-descriptors),
[channel](#channels) and [size limit](#size-limits).

## Wire Format

Every packet starts with a seven-byte frame header, followed by the payload of
its message type. All numbers are little-endian.

| Bytes | Field | Rule |
| ---: | --- | --- |
| 4 | Magic | `0x4F4D4D53` |
| 2 | Version | The connection's selected [wire version](#versioning) |
| 1 | Message type | A defined `RealtimeMessageType` |

A packet is at most 1,200 bytes, and an unreliable packet at most 1,023 bytes,
LiteNetLib's single-packet limit. Decoders reject wrong headers, truncated
payloads, and trailing bytes. Encoders throw `ArgumentException` for invalid
values and `InvalidOperationException` for a packet above the limit. LiteNetLib
carries the packets in its own packets, and every UDP datagram that carries
those is clear or sealed, as [Transport Security](#transport-security)
describes.

| Wire type | Encoding |
| --- | --- |
| `u8`, `u16`, `u32`, `u64`, `i16`, `i24`, `i32`, `i64` | Fixed-size integers; `i24` is three bytes of a signed value from -8,388,608 to 8,388,607 |
| `vu32`, `vu64`, `vi32`, `vi64` | Variable-length integers for ids and counts that are small nearly always: seven bits per byte, the lowest first, with the high bit set in every byte but the last. The `vi` types hold no negative value. A value has one encoding, the shortest, and any other is rejected |
| `f32` | IEEE single; NaN and infinities are rejected in both directions |
| `bool` | One byte written as 0 or 1; any non-zero byte reads as true |
| `guid` | 16 bytes in the order of .NET `Guid.ToByteArray` |
| Text | A `u16` UTF-8 byte length, then the bytes. Text has 1 to the limit of UTF-16 characters, or 0 where blank text is allowed, and at most four bytes per allowed character; invalid UTF-8 is rejected |
| Enum | One byte; undefined values are rejected |
| Array | A `u8` count, then the elements |

## Transport Security

Everything that a client and SimulationWorker exchange over UDP is encrypted
and authenticated once the join is under way, LiteNetLib's own headers,
acknowledgements, and pings included, and the secret that makes it so never
travels over UDP. There is one mode: no setting turns sealing off, also not in
Development, so the tests, the bots, the load generator, and the benchmarks run
the same transport as the client. The shared code is in
`src/Shared/GameProtocol/Runtime/Security`.

### Join Ticket And Keys

A join ticket is two things, as
[Join Tickets And Simulation Sessions](SERVICE_FEATURES.md#join-tickets-and-simulation-sessions)
describes: a public ticket id, which may travel in clear, and a transport key,
32 random bytes from GameService's cryptographic random source, which only the
HTTPS answers carry: the join answer to the client, and the consume answer to
the worker. From the transport key every side derives its keys with HKDF-SHA256
(RFC 5869, no salt, `RealtimeTransportKeys`), each with its own label:

| Key | HKDF label | Used by |
| --- | --- | --- |
| Proof key | `Mmorpg.Realtime.v1 join proof` | The client to prove the ticket, GameService to check the proof |
| Client-to-worker key | `Mmorpg.Realtime.v1 client to worker` | The client to seal, the worker to open |
| Worker-to-client key | `Mmorpg.Realtime.v1 worker to client` | The worker to seal, the client to open |

Nothing uses the transport key itself. The worker zeroes the transport key and
the proof key as soon as it derived the datagram keys, and every side zeroes its
keys when the connection ends.

### The Join

The LiteNetLib connect stays in clear and carries nothing secret: the
connection key only filters unrelated traffic. The client then sends
`JoinRequest` with:

- `TicketId`: the ticket's public id, a `guid`.
- `ClientNonce`: 16 fresh random bytes (`JoinNonceSize`).
- `Proof`: 32 bytes (`JoinProofSize`), HMAC-SHA256 with the proof key over the
  ASCII label `Mmorpg.Realtime.v1 join request`, the protocol version as a
  `u16`, the ticket id as 16 bytes in the order of `Guid.ToByteArray`, the
  Shard id that the ticket was issued for as a `u16` UTF-8 length and its bytes,
  and the nonce. `RealtimeJoinProof` makes and checks it.

The worker forwards the id, the nonce, the proof, and the protocol version in
its consume call. GameService checks the proof against the ticket's stored key
in constant time before it takes any lock or changes anything, so whoever saw
only the ticket id can neither join with it nor burn it, and a wrong proof is
answered exactly like an unknown ticket. On success the consume answer carries
the transport key to the worker with the session. The call between worker and
GameService is trusted to be private: it must run over TLS or a private
network, because it carries the key.

### Sealed Datagrams

A LiteNetLib packet layer seals and opens whole datagrams, so LiteNetLib's own
packets are sealed too. Its first byte says what follows:

| Bytes | Clear datagram | Sealed datagram |
| ---: | --- | --- |
| 1 | `0` | `1` |
| 8 | | The counter, little-endian |
| n | The LiteNetLib packet | The LiteNetLib packet encrypted |
| 16 | | The tag |

The cipher is ChaCha20-Poly1305 as RFC 8439 defines it. The nonce is four zero
bytes followed by the counter, and the marker byte and the counter are the
associated data, so a changed counter fails the tag. Each direction of each
session has its own key and its own counter, which starts at 0 and is never
used twice. A sealed datagram is 25 bytes longer than its packet and a clear
one 1 byte. Every `NetManager` sets `MtuOverride` to 1,024, so LiteNetLib's
packets keep the limits of [Wire Format](#wire-format) and a datagram is at most
1,049 bytes.

### When Sealing Starts

There is no downgrade:

- The worker installs the keys for the peer's endpoint the moment the consume
  call succeeded, before the join's acceptance. From then on it seals every
  datagram to that endpoint, its answer to the join included, and drops every
  clear datagram from it.
- The client has the keys before it connects. It sends clear datagrams until
  the first sealed datagram of the worker authenticates; from then on it seals
  everything it sends and drops every clear datagram it receives. Clear
  datagrams of the client that were on their way at the switch are dropped by
  the worker, and LiteNetLib sends what was reliable again.
- Before its keys, a clear datagram may carry only LiteNetLib's connection
  control: the connect, its accept, acknowledgements, pings, the disconnect and
  its confirmation, and from the client also the reliable ordered session
  channel that carries `JoinRequest`. `RealtimeClearDatagramRules` checks this,
  inside merged packets too, and refuses fragments, because the first one makes
  LiteNetLib reserve room for as many as it names. A forged clear packet on another channel would
  otherwise wait in LiteNetLib for the packets before it and arrive after the
  switch as if sealed. The worker therefore says why it refuses a peer without
  keys only in the data of the disconnect, as
  [The Reason In The Disconnect](#the-reason-in-the-disconnect) describes.
- A peer without keys reaches only the join route; the worker handles no other
  message from it, because `RealtimeMessageDispatcher` routes a peer without a
  session through the unauthenticated table, which holds only `JoinRequest`,
  and the session is set only after the keys are installed.
- A datagram that does not authenticate is dropped and counted, never answered.
  Each side keeps a replay window of 1,024 counters per session
  (`RealtimeReplayWindow`): a counter seen before, or older than the window, is
  dropped. Only a datagram that authenticated moves the window.
- The keys go when the peer disconnects or its session ends. A disconnect that
  the worker sends keeps the peer's keys until the client confirms it or
  LiteNetLib gives up, so the disconnect that LiteNetLib sends again every
  300 ms after a lost one is still sealed. A reconnect uses a new ticket and so
  new keys; a datagram of an earlier session opens nothing of the next one, even
  from the same endpoint.

The worker counts the datagrams, their bytes, the sealing overhead, and the
dropped datagrams by reason, as
[Realtime UDP Transport](SERVICE_FEATURES.md#realtime-udp-transport) describes.

### Cipher Implementations

One small interface, `IRealtimeAead`, has two implementations that produce the
same bytes. Both are tested against the RFC 8439 vectors and against each other
with random inputs.

| Implementation | Where |
| --- | --- |
| `RealtimePlatformChaCha20Poly1305` | The platform's `System.Security.Cryptography.ChaCha20Poly1305`, where `IsSupported` says so: SimulationWorker and the tools. Only the .NET 10 build of the shared library compiles it. A worker whose platform has none logs one warning at its start and uses the managed one |
| `RealtimeManagedChaCha20Poly1305` | Written from RFC 8439, with a constant-time tag comparison: the Unity client in the Editor and in an IL2CPP player, whose class libraries have no ChaCha20-Poly1305 |

`RealtimeAead.Create` picks the platform implementation when it is supported
and the managed one otherwise. HKDF and the proof use `HMACSHA256`, which every
runtime has. No third-party cryptography package is used.

### What It Stops And What It Does Not

It stops whoever sits on the path from reading the traffic, from changing,
injecting, or replaying a datagram without being noticed, and from joining
with, or burning, a ticket whose id it saw. It does not stop:

- Denial of service on the path: dropping, delaying, or flooding datagrams, or
  forging the clear connection control before the keys, such as a disconnect.
- A flood of connects with forged source addresses. The worker keeps nothing for one that it
  refuses, and a new connect takes the place of the oldest one that sent no join for a second, so
  [its admission](SERVICE_FEATURES.md#realtime-udp-transport) holds up to about 256 silent connects a
  second. More of them crowd out the joins of real players, while those in the World play on. So
  do fewer that each forge a join as well: it holds its place until GameService refused the ticket,
  and LiteNetLib sends the refusal to the forged address every 300 ms for ten seconds.
  To stop that, a client would have to prove its address before the worker keeps anything for it,
  which is a change of the protocol. A host with protection against floods is the answer until then.
- A compromised GameService or SimulationWorker, or a compromised client:
  each of them holds the keys of the sessions it serves.
- A reader of the consume call between worker and GameService, which therefore
  must be private.
- Traffic analysis: the sizes and timing of datagrams stay visible.

## Schema And Generator

`src/Shared/GameProtocol/Schema~/realtime-protocol.json` describes the protocol
once. Unity ignores folders that end in a tilde, so the schema needs no `.meta`
files and stays out of client builds. `realtime-protocol.schema.json` next to it
gives editors validation and completion. `tools/ProtocolGenerator` reads the
schema strictly, rejects unknown properties, duplicate names or ids, and invalid
values with the JSON path of the problem, and writes
`src/Shared/GameProtocol/Runtime/Generated`.

The schema holds:

- `protocol`: the namespace, version, magic, connection key, packet limits,
  channel count, and channels.
- `limits`: named length and count limits. `public` limits become
  `RealtimeProtocolLimits` constants, which content compilers must fit;
  `protocol` limits become public `RealtimeProtocol` constants; `private`
  limits stay inside `RealtimeProtocol`.
- `enums`: every protocol enum with its family and byte values.
- `structs`: value types that messages and other structs contain, such as
  `PlayerState`.
- `messages`: every message type with its id, family, direction, channel,
  delivery, and fields. The generator writes its model class and its codec.

The content compilers fit the public limits: item catalog tags and equipment
slot ids stay within `MaximumSlotTagLength` and `MaximumEquipmentSlotIdLength`
(64), and a Bag slot accepts at most `MaximumSlotTags` (16) tags. A test keeps
the `ItemCatalogFormat` limits within `RealtimeProtocolLimits`.

The generator owns `Runtime/Generated`. `RealtimeProtocol.Core.g.cs` holds
`RealtimeMessageType`, the protocol constants, `RealtimeProtocolLimits`, and the
message descriptors. One file per family holds that family's enums, structs,
generated messages, their `Encode` and `TryDecode` methods, and their
validation. The generator writes each `.meta` file itself with a GUID derived
from the package path, so no Unity Editor step is needed and every machine gets
the same GUID. Generated C# stays within C# 8 and .NET Standard 2.1, because the
.NET project compiles it with C# 8, which Unity's C# 9 compiler also accepts.

Encoding validates the value, computes the exact packet size with generated
`SizeOf` methods, allocates one array of that size, and writes it through the
`PacketWriter` in `RealtimeProtocol.cs`. Decoding reads through `PacketReader`, a
view over the packet bytes, so it allocates only the decoded values. Both use
`BinaryPrimitives` for explicit little-endian access, so the bytes do not depend
on the platform. A message with `encodeInto` is also encoded into a
caller's buffer without allocating, as
[Encoding Into A Buffer](#encoding-into-a-buffer) describes.

Every family is generated from the schema. A family folder holds only what the
schema cannot say:

| Family | Hand-written part |
| --- | --- |
| `Session` | None |
| `Movement` | `Movement/RealtimeProtocol.Movement.cs`: cross-field rules |
| `Replication` | `Replication/RealtimeProtocol.Replication.cs`: the player archetype ids and the precision of the remote entity record. `Replication/RealtimeSnapshotRecords.cs`: the codec and the rules of the records in `SimulationSnapshot` |
| `Items` | `Items/RealtimeProtocol.Items.cs`: cross-field rules |
| `Corpses` | `Corpses/RealtimeProtocol.Corpses.cs`: cross-field rules, the shorter `RealtimeCorpseSlot` constructors, and the corpse view closure codes |
| `WorldActors` | `WorldActors/RealtimeProtocol.WorldActors.cs`: cross-field rules |
| `Combat` | `Combat/RealtimeProtocol.Combat.cs`: cross-field rules, the combat, ability, ability bar, and action bar error codes, the size checks of the ability messages, and `RealtimeCombatHealth`, the health rule of a combatant state |
| `Admin` | None |
| `Quests` | `Quests/RealtimeProtocol.Quests.cs`: cross-field rules |
| `Progression` | None |

`RealtimeError` is the generated `Error` struct of the `Session` family.

### Generate And Verify

After a schema change, regenerate and verify from any repository directory:

```powershell
dotnet run --project tools/ProtocolGenerator --configuration Release
dotnet run --project tools/ProtocolGenerator --configuration Release --no-build -- --verify
```

Expected result: the first command prints
`Realtime protocol version <version> generated: <messages> messages, <files> generated files.`
and the second prints the same line with `verified`. The first command rewrites
only changed files and removes files that the schema no longer produces. The
second fails and names the file when a generated file is stale, missing, or not
produced by the schema. `--repository-root <directory>` points the generator at
another checkout.

Commit the schema, `realtime-protocol.lock.json`, the generated `.cs` files, and
their `.meta` files together. When generation reports that the wire contract of
the current protocol version changed, the schema change alters bytes or
acceptance: increase `protocol.version` in the schema and generate again, and the
lock records the new version next to the old ones. No Unity Editor step is
required, because the generator writes the `.meta` files with stable GUIDs and
Unity compiles the new code when it next refreshes.

The quality gate, CI, and `ProtocolGeneratorTests` in `Mmorpg.Tools.Tests` all
fail when a generated file is stale, missing, or not produced by the schema.

## Fields, Structs, And Value Rules

A generated message and a struct list their fields in wire order. The
generated class takes them in the same order in its constructor and exposes
each as a get-only property with the field's description.

| `type` | C# type | Encoding |
| --- | --- | --- |
| `u8`, `u16`, `u32`, `u64` | `byte`, `ushort`, `uint`, `ulong` | Little-endian |
| `i16`, `i24`, `i32`, `i64` | `short`, `int`, `int`, `long` | Little-endian; an `i24` property must hold a 24-bit value |
| `vu32`, `vu64`, `vi32`, `vi64` | `uint`, `ulong`, `int`, `long` | 1 to 5 bytes for 32 bits and 1 to 10 for 64; a `vi` property may not be negative. A struct with one has no fixed size, so an array of it is counted element by element |
| `f32` | `float` | Always finite |
| `bool` | `bool` | One byte |
| `guid` | `Guid` | 16 bytes |
| `string` | `string` | Text as described above; `maxLength` caps it in UTF-16 characters, and it may not be empty or whitespace when encoded unless `blank` allows it |
| An enum name | The enum | One byte; the value must be defined, and a flags value may only combine defined bits |
| A struct name | The struct class | The struct's fields |
| `array` | An array of `items` | A `u8` count from `minCount` to `maxCount`, then the elements |
| `bits8`, `bits16` | One property per entry in `bits`: a `bool`, or with a `width` of 2 or more an unsigned `byte` or `ushort` that must fit that many bits | One or two bytes, lowest bit first; unknown bits are rejected |

Value rules sit next to the type and apply both when encoding and when
decoding:

- `minimum` and `maximum` for integers and floats, inclusive. Integer bounds
  may name a limit.
- `exclusiveMinimum` and `exclusiveMaximum` for floats.
- `nonEmpty` for a `guid` that must not be `Guid.Empty`.
- `"format": "guid"` for a string that `Guid.TryParse` must accept, and
  `oneOf` for a string that must be one of the listed values.
- `lessThan` for an integer that must be below another integer field.
- `distinct` for an array of primitives or enums whose elements must differ,
  and `distinctBy` for an array of structs whose elements must differ in one
  field.

Rules that compare fields in other ways, or need arithmetic, set
`"rules": true` on the struct or message. Its generated validation then also
calls a hand-written `SatisfiesRules` overload in the family folder, for
example `Movement/RealtimeProtocol.Movement.cs`. A missing overload is a
compile error. `SatisfiesRules` runs after every field rule passed, so it may
rely on them.

A message uses `"api": "unwrap"` when it has a single field and its encode and
decode methods should take that value directly, as `CarryStateChanged` takes
`RealtimeCarryState` and `LeaveAccepted` takes its `BodySeconds`. `parameter`
names the encode and decode parameter. An unwrapped struct field may add
`"encodeParameters": "expanded"`, so the encode method takes the struct's fields
instead, as `EncodeJoinRejected(code, message)` builds the `RealtimeError`
itself. A message with `"api": "empty"` has no fields: its encode method takes
nothing, and its decode method only reports whether the packet is valid. No
message uses it today.

Text must not be empty or whitespace unless its field sets `blank`:

- `"blank": "allow"` makes empty and whitespace text valid in both directions,
  so the length prefix may be 0. `WorldInteractionResult.NoticeCode` uses it.
  The `items` object of a string array takes it too, so every element may be
  empty, as the empty slots of `AbilityBarIntent.Slots`,
  `OwnerAbilityBar.Slots`, `ActionBarIntent.Slots`, and `OwnerActionBar.Slots`
  are.
- `"blank": "acceptOnDecode"` keeps the encoder strict but lets the decoder
  accept blank text, so the receiving code decides what blank text means, as
  the Session messages do. On a struct field, such as the `Error` of
  `JoinRejected`, it applies to every text field of that struct, which may then
  contain no struct or array fields. It belongs to message fields only, not to
  struct fields or variant fields.

`"optional": true` writes a struct or string field after its own `bool`, which
is true when the value is present: a struct that is not null, or text that is
not empty or whitespace. An absent struct reads as null and absent text as an
empty string. `RealtimeCorpseSlot` carries its equipment slot and its item this
way.

`"nullAsEmpty": true` makes the constructor turn a null argument into an empty
string or array, as `RealtimeWorldInteractionOpened` does for its capabilities.
It needs an optional string or `"blank": "allow"` on a string, and no
`minCount` on an array.

`sizeConstant` on a fixed-size struct or message, and `emptySizeConstant` on a
message with arrays, become public `RealtimeProtocol` constants such as
`OwnerSimulationSnapshotPacketSize`, so code that budgets packets never repeats
a size by hand.

### Hand-Written Array Codecs

An array of structs whose layout the field types cannot express sets
`"codec": { "minimumSize": 9, "maximumSize": 1000 }`, the bounds of its bytes
with its count. The generator then calls three hand-written methods in the
family folder: `Write<Message><Field>`, `SizeOf<Message><Field>`, and
`TryRead<Message><Field>`, which gets every field before the array. The array
must be the last field of a message without variants, after fields that are
numbers, enums, or bit fields, and a codec never stands in a struct. The
elements keep their generated class and validation; the reader and the writer
of a struct that only such arrays use are not generated. Only
`SimulationSnapshot` uses it, for its [records](#remote-entity-record).

### Encoding Into A Buffer

`"encodeInto": true` on a message adds an encoder that writes into a caller's `Span<byte>`
instead of allocating a packet, for a path that sends many packets per tick:

`Encode<Message>(destination, members)` takes every member, a struct field's
members named after the field, such as `stateIsGrounded`, validates them as the
message's validation does, writes the whole frame, and returns how many bytes it
wrote. The message has no `rules` and no variants, and its fields are numbers,
enums, bit fields, or structs of them. A struct field with `rules` needs a
hand-written `Satisfies<Struct>Rules(members)` beside the struct's own rule,
which the encoder calls.

It throws `ArgumentException` for an invalid value or a destination that is
too short. The option shapes only the C# API, so the wire contract and its
fingerprint stay the same. `OwnerSimulationSnapshot` uses it. The records of a
`SimulationSnapshot` have their own functions for the same purpose, so the worker
builds every snapshot packet without allocating.

## Variants And Conditional Fields

A field with `"when": "!Succeeded"` is a struct that is written only while the
named earlier `bool` field is false, or true without the `!`. Its property is
null otherwise, and validation requires exactly that. The item, corpse, and
world interaction results carry their `Error` this way.

A message whose fields depend on a kind, such as `ItemOperationIntent`, lists
`variants`:

- `discriminator` names the enum field among the message fields that selects a
  case. Every enum value must belong to exactly one case.
- `fields` lists every variant field once, with its type and description. A
  field gets its rules in each case, and `absent` sets the integer value it has
  in cases that do not carry it. Other types use `Guid.Empty`, `0`, an empty
  string, an empty array, or null.
- Each case lists its `kinds`, each with the name of its factory method, and
  the variant fields it writes after the common fields, in wire order, with
  their rules. `parameter` renames a factory parameter and `parameterDefault`
  gives it a default.
- `common` entries apply rules to the message fields in one case. A `fixed`
  entry is written as the model value, which must equal it, and decoded as the
  fixed value whatever the wire carries; factories leave it out.
- A `group` entry is written as a `bool` that is true when its `presence`
  field differs from its absent value, followed by the group's fields only
  when it is true. While the presence field is absent, the other group fields
  must hold their absent values too, because encoding would drop them.

The generated class has an internal constructor for the decoder and one public
factory per kind, so a variant can only be built with its own fields.

## Size Limits

The generator computes the smallest and largest encoded size of every
generated message from its schema. A message with unreliable delivery whose
largest size exceeds 1,023 bytes fails generation, so snapshots provably fit.
A reliable message whose largest size can exceed 1,200 bytes must set
`"runtimeSizeCheck": true`, which makes the risk a visible decision; encoding
such a packet then throws `InvalidOperationException` when it is too large. A
message that cannot exceed the limit must not set it. Text counts as up to
three UTF-8 bytes per allowed UTF-16 character, the most any character encodes
to.

## Message Descriptors

`RealtimeProtocol.TryGetDescriptor` returns the direction, channel, and delivery
of every message type, generated from the schema:

| Id | Message | Family | Direction | Channel | Delivery |
| ---: | --- | --- | --- | --- | --- |
| 1 | `JoinRequest` | Session | Client to server | Session | Reliable ordered |
| 2 | `JoinAccepted` | Session | Server to client | Session | Reliable ordered |
| 3 | `JoinRejected` | Session | Server to client | Session | Reliable ordered |
| 4 | `LeaveRequest` | Session | Client to server | Owner | Reliable ordered |
| 5 | `LeaveAccepted` | Session | Server to client | Session | Reliable ordered |
| 6 | `LeaveRejected` | Session | Server to client | Session | Reliable ordered |
| 7 | `ServerDisconnect` | Session | Server to client | Session | Reliable ordered |
| 8 | `MovementInputBatch` | Movement | Client to server | Movement input | Sequenced |
| 9 | `SimulationSnapshot` | Replication | Server to client | Unreliable receive | Unreliable |
| 10 | `EntitySpawn` | Replication | Server to client | World | Reliable ordered |
| 11 | `EntityDespawn` | Replication | Server to client | World | Reliable ordered |
| 12 | `CarryStateChanged` | Items | Server to client | Owner | Reliable ordered |
| 13 | `ItemOperationIntent` | Items | Client to server | Owner | Reliable ordered |
| 14 | `ItemOperationResult` | Items | Server to client | Owner | Reliable ordered |
| 15 | `CorpsePresenceSnapshotChunk` | Corpses | Server to client | World | Reliable ordered |
| 16 | `CorpseInteractionIntent` | Corpses | Client to server | Owner | Reliable ordered |
| 17 | `CorpseInteractionResult` | Corpses | Server to client | Owner | Reliable ordered |
| 18 | `CorpseViewStateChunk` | Corpses | Server to client | Owner | Reliable ordered |
| 19 | `CorpseViewClosed` | Corpses | Server to client | Owner | Reliable ordered |
| 20 | `WorldActorSpawn` | WorldActors | Server to client | World | Reliable ordered |
| 21 | `WorldActorState` | WorldActors | Server to client | World | Reliable ordered |
| 22 | `WorldActorDespawn` | WorldActors | Server to client | World | Reliable ordered |
| 23 | `WorldInteractionIntent` | WorldActors | Client to server | Owner | Reliable ordered |
| 24 | `WorldInteractionOpened` | WorldActors | Server to client | Owner | Reliable ordered |
| 25 | `WorldInteractionResult` | WorldActors | Server to client | Owner | Reliable ordered |
| 26 | `WorldInteractionClosed` | WorldActors | Server to client | Owner | Reliable ordered |
| 27 | `OwnerSimulationSnapshot` | Movement | Server to client | Unreliable receive | Unreliable |
| 28 | `GatheringState` | WorldActors | Server to client | Owner | Reliable ordered |
| 29 | `CombatIntent` | Combat | Client to server | Owner | Reliable ordered |
| 30 | `CombatIntentResult` | Combat | Server to client | Owner | Reliable ordered |
| 31 | `CombatantState` | Combat | Server to client | World | Reliable ordered |
| 32 | `CombatEventBatch` | Combat | Server to client | World | Reliable ordered |
| 33 | `OwnerCombatState` | Combat | Server to client | World | Reliable ordered |
| 34 | `OwnerItemQuantityChanged` | Items | Server to client | Owner | Reliable ordered |
| 35 | `OwnerItemStateChanged` | Items | Server to client | Owner | Reliable ordered |
| 36 | `EntityAppearanceChanged` | Replication | Server to client | World | Reliable ordered |
| 37 | `AppearanceIntent` | Replication | Client to server | Owner | Reliable ordered |
| 38 | `AppearanceIntentResult` | Replication | Server to client | Owner | Reliable ordered |
| 39 | `AdminIntent` | Admin | Client to server | Owner | Reliable ordered |
| 40 | `AdminIntentResult` | Admin | Server to client | Owner | Reliable ordered |
| 41 | `AdminStateChanged` | Admin | Server to client | Owner | Reliable ordered |
| 42 | `QuestIntent` | Quests | Client to server | Owner | Reliable ordered |
| 43 | `QuestIntentResult` | Quests | Server to client | Owner | Reliable ordered |
| 44 | `QuestLogChanged` | Quests | Server to client | Owner | Reliable ordered |
| 45 | `QuestDropInCorpse` | Quests | Server to client | Owner | Reliable ordered |
| 46 | `GameServiceAvailabilityChanged` | Session | Server to client | Owner | Reliable ordered |
| 47 | `OwnerProgressionChanged` | Progression | Server to client | Owner | Reliable ordered |
| 48 | `EntityLeveledUp` | Progression | Server to client | World | Reliable ordered |
| 49 | `OwnerCharacterStats` | Combat | Server to client | Owner | Reliable ordered |
| 50 | `OwnerPlaceTransition` | Movement | Server to client | Owner | Reliable ordered |
| 51 | `AbilityIntent` | Combat | Client to server | Owner | Reliable ordered |
| 52 | `AbilityIntentResult` | Combat | Server to client | Owner | Reliable ordered |
| 53 | `OwnerAbilityState` | Combat | Server to client | World | Reliable ordered |
| 54 | `AbilityBarIntent` | Combat | Client to server | Owner | Reliable ordered |
| 55 | `AbilityBarIntentResult` | Combat | Server to client | Owner | Reliable ordered |
| 56 | `OwnerAbilityBar` | Combat | Server to client | Owner | Reliable ordered |
| 57 | `ActionBarIntent` | Combat | Client to server | Owner | Reliable ordered |
| 58 | `ActionBarIntentResult` | Combat | Server to client | Owner | Reliable ordered |
| 59 | `OwnerActionBar` | Combat | Server to client | Owner | Reliable ordered |
| 60 | `PartyIntent` | Social | Client to server | Social | Reliable ordered |
| 61 | `PartyState` | Social | Server to client | Social | Reliable ordered |
| 62 | `PartyInvitation` | Social | Server to client | Social | Reliable ordered |
| 63 | `PartyNotice` | Social | Server to client | Social | Reliable ordered |
| 64 | `PartyLootRoll` | Social | Server to client | Social | Reliable ordered |
| 65 | `ChatSend` | Social | Client to server | Social | Reliable ordered |
| 66 | `ChatMessage` | Social | Server to client | Social | Reliable ordered |
| 67 | `ChatResult` | Social | Server to client | Social | Reliable ordered |
| 68 | `ChatSilence` | Social | Client to server | Social | Reliable ordered |
| 69 | `EntityToolChanged` | Replication | Server to client | World | Reliable ordered |

The session channel is 0, the movement input channel 1, the world channel 2,
the owner channel 3, and the social channel 4, as [Channels](#channels) describes, and the client
receives unreliable packets on channel 0. SimulationWorker builds its route
table from the descriptors and sends every reliable message on the channel its
descriptor names, the Unity client and the bots check the channel and delivery
of every message against its descriptor, and
`RealtimeReplicationContractTests` checks that every packet the worker sends
travels as its descriptor says. The owner snapshot is small enough to stay
prioritized at the snapshot rate, while remote snapshots carry
application-level tick and chunk metadata.

## Channels

LiteNetLib orders a reliable channel only within itself, and one lost packet
holds back everything behind it on its channel until its resend arrives. The
reliable messages therefore travel on four reliable ordered channels, so that
a lost packet of one stream never holds back the others:

| Channel | Id | Carries |
| --- | ---: | --- |
| Session | 0 | `JoinRequest`, `JoinAccepted`, `JoinRejected`, `LeaveAccepted`, `LeaveRejected`, and `ServerDisconnect`: the join, the answers to a leave, and the message that says why a connection ends, which [The Reason In The Disconnect](#the-reason-in-the-disconnect) also puts into the disconnect |
| World | 2 | `EntitySpawn`, `EntityDespawn`, `EntityAppearanceChanged`, `EntityToolChanged`, `WorldActorSpawn`, `WorldActorState`, `WorldActorDespawn`, `CorpsePresenceSnapshotChunk`, `CombatantState`, `CombatEventBatch`, `OwnerCombatState`, `OwnerAbilityState`, and `EntityLeveledUp`: what the client builds its picture of the World from, in order |
| Owner | 3 | Intents and answers for items, corpses, world interaction, combat and abilities, looks, admin tools and quests. Also `CarryStateChanged`, `OwnerItemStateChanged`, `OwnerItemQuantityChanged`, `CorpseViewStateChunk`, `CorpseViewClosed`, `WorldInteractionOpened`, `WorldInteractionClosed`, `GatheringState`, `OwnerProgressionChanged`, `OwnerCharacterStats`, `OwnerPlaceTransition`, `OwnerAbilityBar`, `OwnerActionBar`, `QuestLogChanged`, `QuestDropInCorpse`, `AdminStateChanged`, `GameServiceAvailabilityChanged` and the client's `LeaveRequest` |
| Social | 4 | Party actions, state and chat in order, independently of world and owner updates |

The rule for choosing a channel: a message goes on the channel of every
message that its receiver needs to have handled before it, so that a lost
packet can delay it but never put it before them. Messages without such a need
between them go on different channels. The dependencies are:

| Message | Needs before it, so on one channel with it |
| --- | --- |
| `CombatantState` | The `EntitySpawn` or `WorldActorSpawn` of its combatant: the client fails a state without presence |
| `EntityAppearanceChanged` | The `EntitySpawn` of its player: the client drops a look of a player it does not see, so a newer look must not arrive before an older spawn |
| `EntityToolChanged` | The `EntitySpawn` and every earlier `EntityAppearanceChanged` of its player: it changes one part of the look they carry |
| `WorldActorState`, `WorldActorDespawn` | The spawn and the earlier states of the actor, by revision |
| `CombatEventBatch`, `OwnerCombatState`, `OwnerAbilityState` | The combatants and the combat they show, in simulation order, so the cooldowns of a use arrive with its `AbilityReleased` |
| `CorpsePresenceSnapshotChunk` | The chunks of its own snapshot |
| `ItemOperationResult`, `CorpseInteractionResult`, `OwnerItemStateChanged`, `OwnerItemQuantityChanged`, `CarryStateChanged` | Each other: they carry the carry state, whose revision the client takes only ascending and fails when it goes back, and a result whose committed change has not arrived makes the client read its inventory again over HTTP |
| `WorldInteractionResult`, `GatheringState` | The `OwnerItemStateChanged` of the item-state revision they name, for the same reason, and the `WorldInteractionOpened` of their interaction |
| `WorldInteractionClosed` | The `WorldInteractionOpened` of its interaction, or the client would keep an interaction open that the worker closed |
| `OwnerProgressionChanged` | The `OwnerItemStateChanged` of the same operation; the `QuestLogChanged` and the result of that operation need it in turn, so the client knows the level and experience a reward or a kill brought when it shows them |
| `OwnerCharacterStats` | Nothing: every sheet is whole and replaces the one before. It leaves in the same tick as the `OwnerCombatState` with the new maximum health, which the world channel carries, so a lost packet can delay one of the two a little |
| `OwnerPlaceTransition` | Nothing: it names its server tick, and the unreliable owner snapshots from that tick on carry the new position whatever order they arrive in. The `EntityDespawn` that the other viewers get goes on the world channel to them, never to the owner |
| `OwnerAbilityBar`, `AbilityBarIntentResult` | Each other: the stored bar comes before the answer to the change that stored it. A bar is whole and replaces the one before, and an ability intent never needs it before it, because the worker reads the bar in the combat phase |
| `OwnerActionBar`, `ActionBarIntentResult` | Each other, as the ability bar's: the stored bar comes before the answer to the change that stored it. The use of an item never reads the action bar |
| `QuestLogChanged`, `QuestIntentResult` | The `OwnerItemStateChanged` and the `OwnerProgressionChanged` of the same operation, and the earlier quest log changes by revision |
| `EntityLeveledUp` | The `EntitySpawn` of the player it names, so the client knows whom it shows the level-up on |
| `CorpseViewStateChunk`, `CorpseViewClosed` | The `CorpseInteractionResult` that opened or changed the view, and the earlier chunks of the view |
| Every intent result | Its intent, and the answers to the intents sent before it |
| `GameServiceAvailabilityChanged` | The refusals with `game_service_unavailable` sent before it, which the client forgets when GameService answers again |
| `LeaveRequest` | Earlier owner intents. A party action travels independently, so the worker can end a session before it receives that action. |
| `LeaveAccepted`, `ServerDisconnect`, `JoinRejected` | Nothing: they end the session, so whatever the other channels still carry is dropped and never shown as a failure |

Three dependencies cross the channels and are resolved where the message
arrives instead:

- Every message of the world, owner and social channels needs `JoinAccepted`. Since
  a lost `JoinAccepted` lets them arrive first, the client and the bots hold
  such a message while the join waits for its answer and handle the held
  messages in the order they arrived right after it; at most 8,192, beyond
  which the join fails with `join_backlog_overflow`.
- `WorldInteractionOpened` names its actor and the actor's interaction
  revision, but the actor's newer state or its despawn can arrive first on the
  world channel. The client opens an interaction whose revision is older than
  the actor's, and opens nothing for an actor it no longer sees, without a
  failure; the worker closes such an interaction in order on the owner channel,
  because it closes every interaction whose actor went, stopped, or changed.
- Some owner messages name entities of the world channel, such as a combat
  target, a corpse of `QuestDropInCorpse`, or the look after an equip. The
  client shows them as they come and never fails on an entity it does not see.

At the end of a session, `LeaveAccepted` or `ServerDisconnect` can arrive
before world state or answers that the worker sent before it. The client drops
them, as it drops every message in the `Leaving` state and after the end, and
the worker disconnects once the session channel's message is acknowledged, so
LiteNetLib does not resend what the other channels still hold. Nothing durable
is lost: what GameService committed is read again on the next join.

## Session Messages

- `JoinRequest` carries the join ticket's public id, a client nonce, and the
  proof that the client holds the ticket's transport key, as
  [The Join](#the-join) describes; an empty ticket id is refused with
  `missing_join_ticket`. `JoinAccepted` carries the simulation
  session, account, and character identity, the Shard and World identity, the
  controlled entity id, the simulation and collision revisions, the join and
  session expiry times, whether the join was a reconnect, the carry state, the
  movement settings, the initial player state, and `ShardRules`, so the client
  knows whether a click on another character attacks.
- `LeaveRequest` names the simulation session to leave. `LeaveAccepted`
  carries `BodySeconds`, 0 to 3,600: how many seconds the character's body
  stays in the world after the leave, longer while it is attacked, or 0 when it
  left the world at once. The client returns to character select either way, as
  [Lingering Bodies](SERVICE_FEATURES.md#lingering-bodies) describes.
- `GameServiceAvailabilityChanged` (46, protocol 41) carries `Available`,
  whether GameService answers the worker. The worker sends it to every joined
  peer once per change of its availability, and right after `JoinAccepted` to a
  peer that joins or reconnects while GameService does not answer; a joined
  peer that has heard nothing takes GameService as answering. While it does
  not, the worker refuses items, trade, and quests with
  `game_service_unavailable`. Only a refused action shows a message, as
  [GameService Outage](SERVICE_FEATURES.md#gameservice-outage) describes. The
  client handles it while joined, drops it while leaving, and holds it while a
  join waits for its answer, as [Channels](#channels) describes.
- `JoinRejected`, `LeaveRejected`, and `ServerDisconnect` carry an `Error`: a
  code of up to `MaximumErrorCodeLength` (64) characters and a message of up to
  `MaximumErrorMessageLength` (512). Decoders accept blank text, and the
  receiving code decides what it means.
- The code of an `Error`, of a closure, or of a notice also chooses the text
  that the client shows, as [Messages](../content/README.md#messages)
  describes. The message next to a code is an English explanation for logs,
  which no player reads. A message whose text needs values carries them next to
  its code as up to `MaximumMessageArguments` (4) `MessageArgument` entries:
  a `Name`, which is the placeholder of the client's text, a letter followed by
  letters and digits, a `Kind`, and a `Value`. `Kind` `Text` shows the value as
  it is, such as a number, and `TextKey` makes it a key of the client's text
  tables, such as the name of a tool kind. One message has no two arguments of
  the same name.
- Error codes, closure codes, and despawn reasons are ordinary text up to the
  error-code limit, so a new code needs no new protocol version. The stable
  codes are listed in [Realtime Codes](SERVICE_FEATURES.md#realtime-codes).
  `EntityDespawn.Reason` and `WorldActorDespawn.Reason` are informational, such
  as `out_of_interest`, `left_shard`, `teleported`, `transition`, or `died`.

### The Reason In The Disconnect

A connection that the worker ends carries the message that says why twice: as a
reliable message on the session channel, and as the data of LiteNetLib's
disconnect (`NetManager.DisconnectPeer(peer, data)`, which the client reads as
`DisconnectInfo.AdditionalData`). The data is one whole encoded packet, frame
header included, of `LeaveAccepted`, `ServerDisconnect`, or `JoinRejected`, the
message the worker sent reliably just before, and the stop notice of a stopping
worker is such a `ServerDisconnect`. LiteNetLib sends the disconnect again every
300 ms until the client confirms it, and stops resending the reliable packets
that still wait for their acknowledgement, so the data is what reaches the
client when the reliable copy was lost or held back behind a lost packet. How
long the worker waits before it disconnects is in
[Realtime UDP Transport](SERVICE_FEATURES.md#realtime-udp-transport). A peer
whose keys the worker has not installed yet drops every clear packet on a
channel, as [When Sealing Starts](#when-sealing-starts) describes, so the worker
sends it the message only as the data of the disconnect, which follows at once,
such as a `JoinRejected` for a ticket that GameService refused.

The data is at most 1,014 bytes: LiteNetLib puts it into one disconnect packet
behind a 9-byte header, and attaches it only while that packet stays below the
MTU of 1,024 bytes, which never grows because MTU discovery is off. Above the
limit it would deliver zero bytes of the same length instead. `LeaveAccepted`
always fits; a `ServerDisconnect` or `JoinRejected` that does not fit travels in
the data with its code whole and its log message cut to fit, while the reliable
copy keeps the whole message.

A client that gets a disconnect with data handles the data exactly as if the
message had arrived on its channel, but only while it has not handled
that message yet; the client and the bots accept only the three message types
there and treat any other data as a disconnect without data.

## Movement Input And Paths

Every `MovementInput` names the path the player follows with `PathId`, or 0 to
stand. `MovementInputBatch` carries up to `MaximumInputBatchSize` (4) inputs and
an optional `Path` with its id and 1 to `MaximumMovementPathWaypoints` (32)
waypoints. The hand-written rule requires the path id to equal the path id of
the newest input in the batch, so a path always travels with the inputs that
name it and can never arrive after them. The client keeps sending the path until
an owner snapshot reports that path id. A batch whose newest input names a path
the worker never received is a protocol error, `unknown_movement_path`.

`OwnerSimulationSnapshot.LastProcessedInputSequence` names the newest input the
worker processed, and the state in the same snapshot is the state right after
it. The worker may take steps ahead of a late input along the current path, a
few or, through a silence of the line, up to its path continuation, as
[Server-Authoritative Movement](SERVICE_FEATURES.md#server-authoritative-movement)
describes; those steps never appear in the owner snapshot until their input
arrived, so the client replays exactly the inputs after the acknowledged one.
Remote `SimulationSnapshot` records carry the current state, including such
steps.

`OwnerSimulationSnapshot` ends with `MovementPathProgress`: the followed path id,
the next waypoint index, at most 32, which equals the waypoint count once the
path ended, and the consecutive ticks in which collision blocked the path.
Without a path, the index and the blocked ticks must be 0. A remote
`EntitySnapshot` carries no velocity and no path data, as
[Remote Entity Record](#remote-entity-record) describes. `MovementSettings`
carries the tick and snapshot rates, the walk speed, turn rate, falling, the
World bounds and ground height, and the character capsule and motor settings
that the client predicts with.

`OwnerPlaceTransition` (50, protocol 50) tells the owner that the worker moved
its character through a transition between two places of the World, as
[Places And Transitions](PROJECT_ARCHITECTURE.md#places-and-transitions)
describes. `TransitionId` is the transition's id in the World manifest, up to
`MaximumIdentifierLength` (128) characters and not blank, `ArrivalEnd` the
index, 0 or 1, of the end at whose arrival the character now stands, and
`ServerTick` the tick of the move; the owner snapshots from that tick on carry
the new position. The worker sends it in the tick of the move, and the other
viewers get an `EntityDespawn` with the reason `transition` instead. The client
handles it while joined, drops it while leaving, and holds it while a join waits
for its answer, and raises the movement channel's
`OwnerPlaceTransitionReceived` event, on which the client covers the World and
turns the camera, as
[Places And Transitions](UNITY_CLIENT_ARCHITECTURE.md#places-and-transitions)
describes.

## Replication Messages

`EntitySpawn` announces a player entity with its kind, persistent id, display
name, archetype, server tick, initial state, and look. It and the
`WorldActorSpawn` and `CombatantState` that follow it travel on the world
channel in bursts that a budget per connection bounds, and the despawns of what
leaves the view share it, so a crowd that enters or leaves a view can never fill
the reliable queue that disconnects a peer, as
[Interest Management](SERVICE_FEATURES.md#interest-management) describes. A
remote simulation snapshot chunk carries the snapshot sequence, server tick,
chunk index and count, the origin of its positions, and up to
`MaximumSnapshotEntitiesPerChunk` (124) `EntitySnapshot` records, as many as fit
the 1,023-byte unreliable packet: the 24 bytes of the frame header and chunk
fields, and 8 to 12 bytes per record.

### Remote Entity Record

An `EntitySnapshot` carries only what a client shows of another entity,
quantized. `Replication/RealtimeSnapshotRecords.cs` writes the records of a
chunk by hand, ascending by entity id, each as one little-endian `u64`:

| Bits | Field | Encoding |
| ---: | --- | --- |
| 0 to 15 | `QuantizedX` | The low 16 bits of its step of 1/128 m |
| 16 to 31 | `QuantizedY` | `i16` in steps of 1/64 m |
| 32 to 47 | `QuantizedZ` | The low 16 bits of its step of 1/128 m |
| 48 to 57 | `YawStep` | Steps of 360/1024 degrees |
| 58 | `IsGrounded` | |
| 59 to 63 | `EntityId` | How many ids lie between this one and the one before it in the chunk, which is 0 for the first. 28 to 31 mean at least 28: 1 to 4 bytes after the `u64` hold the rest, little-endian, in as few bytes as hold it |

The chunk's `OriginX` and `OriginZ`, `i16` in steps of 2 m, complete x and z: a
position is the step with those low 16 bits that lies from 32,768 steps below
the origin to 32,767 above it, so a record reaches 256 m from the origin. The
worker takes the origin nearest to the recipient's own entity. `ExitRadius`,
within which an entity stays in view, may be at most 240 m for that reason. An
entity beyond the window, because it or the recipient was just moved, stays due
until the next interest refresh takes it out of the view.

Nothing in a chunk refers to another packet. A chunk that is lost, late, or
reordered harms no other, a client needs no state to decode one, and the worker
keeps none about what a client received. That is why the record is relative to
an origin in its own chunk and not to an earlier record of the entity: deltas
need acknowledged baselines per recipient, and every recipient would get
records of its own to compute instead of the same 59 bits.

The precision is in `Replication/RealtimeProtocol.Replication.cs`. The worker rounds every value to
the nearest step and clamps it to the range: x and z reach from -65,536 m to
65,535.99 m in steps of 7.8 mm, y from -512 m to 511.98 m in steps of 15.6 mm,
and the yaw any facing in steps of 0.35 degrees. A client multiplies back with
`PositionX`, `PositionY`, `PositionZ`, and `YawDegrees`, so it shows a position
within half a step of the worker's. A World manifest refuses bounds beyond
65,535 m on x and z and a ground height or spawn beyond 511 m, as
`WorldManifestValidator` checks. The worker gives out entity ids from 1 up to
4,294,967,295 and refuses more. The record carries no velocity and no input
sequence: the client derives the velocity it needs from the positions it
interpolates, as
[Remote Players](UNITY_CLIENT_ARCHITECTURE.md#remote-players) describes.

A remote snapshot carries a record of an entity only when it is due for that
recipient, as
[Entity Registry And Replication](SERVICE_FEATURES.md#entity-registry-and-replication)
describes: when the entity entered the view, changed, stopped changing a few
snapshots before, or waits for its refresh, at least about once a second. So
the records of one entity arrive at uneven intervals, a record at the same
position as the one before says the entity stands there, and a client keeps
showing an entity it got no record of. The recipient's own entity is never in
it; its owner snapshot carries it. A recipient with nothing due gets no remote
snapshot.

A Mob that can walk travels in `SimulationSnapshot` like a remote player: an
`EntitySnapshot` with the Mob's world actor entity id. The first tick it stands
still sends one reliable `WorldActorState` with its rest pose and a newer state
revision. Clients skip snapshot entities they do not know.

### Player Archetypes

`EntitySpawn.ArchetypeId` names how the client presents a player entity. It is
free text on the wire, and the hand-written `RealtimePlayerArchetypeIds` in the
Replication family holds the values both sides use, so adding one changes
neither the wire format nor the protocol version:

| Archetype | Meaning |
| --- | --- |
| `player.default` | A character that a person plays. |
| `player.development_bot` | A synthetic development bot from `tools/ActiveSimulationBots`. |

The Unity client presents a spawn with any other archetype as nothing and logs
a warning.

### Character Appearance

`CharacterAppearance` sends every client how a player looks, as
[The Look On The Server](EQUIPMENT_VISUALS_DESIGN.md#the-look-on-the-server)
describes. It holds the `BodyModel`, such as `Human_Female`, up to
`MaximumAppearanceChoices` (16) `AppearanceChoice` structs, each a `Kind`, an
optional `Slot` for a kind worn per slot such as underwear in `legs`, and an
`Option`, up to `MaximumVisibleEquipment` (8) `VisibleEquipment` structs, each an
equipment slot and an item definition with distinct slots, `HeadwearLowered`,
and an optional `ToolInUse`. Kinds and slots are at most
`MaximumAppearanceKindLength` and `MaximumAppearanceSlotLength` (32)
characters, body models, options, and definitions at most
`MaximumAppearanceNameLength` (64), and the tool definition at most
`MaximumDefinitionIdLength` (128).

- `EntitySpawn` ends with the player's `Appearance`. The worker fills it from the
  look GameService sent with the join ticket and the items of the visible
  equipment slots of `content/characters/appearance.json` in their content
  order, and for a development bot from the look and outfit it picks from the
  bot's character id.
- `EntityAppearanceChanged` (36) sends a player's new look, by its entity id, to
  every connection that sees the player and to its owner, at once within the
  detail radius and as the newest look once a second beyond it, as
  [Detail Radius](SERVICE_FEATURES.md#detail-radius) describes. The owner gets
  its own look after the join, since it never receives a spawn of its own
  player. The worker sends it when the look, the visible equipment or the
  headwear changed, and the client drops a change for a player it does not see.
- `EntityToolChanged` (69) carries the entity id and the new `ToolInUse` alone,
  to the same connections, when nothing else of the look changed. Everybody who
  gathers takes a tool out and puts it away again and again, and the whole look
  is several times as large. A connection out of detail that also missed another
  change of the look gets one `EntityAppearanceChanged` instead.
- `ToolInUse` names the item of the player's Tool slot while it gathers, and is
  empty otherwise and for every corpse; see
  [Tools In Use](EQUIPMENT_VISUALS_DESIGN.md#tools-in-use).
- `AppearanceIntent` (37) asks to lower the headwear (`LowerHeadwear` = 1), raise
  it (`RaiseHeadwear` = 2), or in Development set another body model and look
  (`SetDevelopmentLook` = 3, with `BodyModel` and `Choices`). The worker answers
  with `AppearanceIntentResult` (38), which echoes the operation id and kind;
  the new look follows as `EntityAppearanceChanged`.
- `CorpsePresence` ends with an optional `Appearance`: a player corpse shows the
  dead character's body model, look, and headwear, with the items still in the
  corpse's equipment section, and a Mob corpse has none. A corpse whose look
  would not fit one presence packet is sent without it and shows the default
  body.

## Item Messages

- `CarryStateChanged` (12) carries a newer committed carry state: the item-state
  revision, carried weight, and carry capacity, all unitless integers. The worker
  sends it before the newer state affects movement.
- `ItemOperationIntent` (13) carries an operation id, an `ItemOperationKind`
  (`Relocate`, `Equip`, `Unequip`, `SplitStack`, `MergeStacks`, `Destroy`,
  `ClaimRecoveryDelivery`, `SwapContainerItems`, or `Use`), the expected
  character revision, and the variant fields of its kind. `Equip` and
  `MergeStacks` carry a `Quantity` last, the part of the stack they move, or 0
  for the whole stack; `SplitStack` requires one of at least 1. `Use` carries
  only a `DefinitionId` of up to `MaximumDefinitionIdLength` (128) characters,
  the consumable to use, and no item: the worker picks the stack, and its
  result fails with a code of `RealtimeConsumableErrorCodes`
  (`consumable_unknown`, `consumable_busy`, `consumable_on_cooldown`,
  `consumable_no_effect`, `item_not_carried`), `combat_character_dead`, or an item
  code, as [Target-Based Combat](SERVICE_FEATURES.md#target-based-combat)
  lists them. `CorpseInteractionIntent`
  `LootToEquipment` likewise carries a `Quantity` last, 0 for the whole stack.
  `ItemOperationResult` (14)
  correlates it by operation id and carries success, whether the client must
  refresh its inventory, the carry state, the `Error` on failure, and the item,
  container, and Recovery delivery revisions it changed.
- `OwnerItemQuantityChanged` (34) tells the owner that a committed operation it
  did not ask for changed an item's quantity, today only spent arrows: the
  reason, the item-state revision it applies to, the new carry state, the item,
  and its new quantity and revision, both 0 when the stack was used up. The
  client patches its inventory when its known revision matches and refreshes it
  otherwise.

### Owner Item State Changes

`OwnerItemStateChanged` (35) lets the client patch its inventory after a
committed transaction instead of reloading it over HTTP. It carries:

- `OperationId`: the client operation that committed the change, or empty when
  no client intent caused it, such as a gathering yield.
- `PreviousItemStateRevision` and `CarryState`: the revision the change applies
  to and the carry state after it. The hand-written rule requires that the
  carry state's revision is exactly one higher, because every transaction
  advances the item-state revision by one.
- `Currency`: the balance after the change, at least 0.
- `ContainerRevisions`: up to `MaximumItemResultContainerRevisions` (8)
  distinct containers and their new revisions, including containers the
  client does not show, such as a corpse.
- `Items`: up to `MaximumItemStateChanges` (16) distinct `ItemStateChange`
  structs, each an item id, an `ItemStateLocationKind`, and the item's final
  state. `Removed` (1) carries only the id; `Container` (2) carries the
  definition, a quantity of at least 1, the revision, the container, and a slot
  of at least 0; `Equipment` (3) carries the definition, quantity, revision, and
  the equipment slot. The definition and the equipment slot are optional text,
  and each item lists up to `MaximumItemPolicies` (8) active `ItemPolicySummary`
  structs with a kind, a status, and a protection source of up to
  `MaximumItemPolicyTextLength` (64) characters. A Bag in the Bag equipment slot
  also names its `BagContentsContainerId` and `BagContentsRevision`, and the
  change lists every item inside a Bag that the transaction put into the Bag
  slot. A hand-written rule rejects any field that does not belong to the
  location, and contents on anything but equipment.
- `ClaimedRecoveryDeliveryIds`: up to `MaximumItemResultRecoveryDeliveries` (8)
  distinct deliveries that a Recovery claim took out of Recovery Storage, whose
  items the change places elsewhere.

The message can exceed the packet limit, so it sets `runtimeSizeCheck`, and
`RealtimeProtocol.CanEncodeOwnerItemStateChanged` lets the worker check a change
before it encodes it. The worker sends the change only when the transaction
reports every changed item, touches the owner alone, adds no Recovery delivery
other than by a claim, and fits one packet; the client reloads its inventory in every other case. It always goes out before
the carry state and the result of the operation that caused it.

## Corpse Messages

- `CorpsePresenceSnapshotChunk` (15) carries the nearby corpses in chunks of up
  to `MaximumCorpsePresencePerChunk` (6) `CorpsePresence` structs, each with its
  id, position, facing, absolute expiry, whether it is empty, whether the
  recipient may loot it, source, presentation key, and optional look. A
  Mob's corpse belongs to the player the Mob credited, so `IsLootable` differs
  between recipients.
- `CorpseInteractionIntent` (16) carries an operation id, a
  `CorpseInteractionKind`, the corpse, its expected revision, and the variant
  fields of the kind; `CorpseInteractionResult` (17) correlates it and says
  whether the client must refresh the corpse or its inventory.
- `CorpseViewStateChunk` (18) carries a complete snapshot or a targeted delta of
  one corpse view, one section at a time in chunks of up to
  `MaximumCorpseViewSlotsPerChunk` (4) slots, with the base and new revision.
  Every slot carries the tags it accepts, and every corpse equipment slot its
  canonical equipment-slot id.
- Corpse chunks are packed by encoded UTF-8 size under the 1,200 byte limit, and
  one chunked update has at most `MaximumCorpseChunkCount` (256) chunks.

### Corpse Source

`CorpsePresence` and `CorpseViewStateChunk` carry a `CorpseSource`, which says
who left the corpse with exactly one of two optional texts: `CharacterName`,
the name the dead character had, or `ActorDefinitionId`, the actor definition
of the dead Mob. The messages carry no name of a Mob: the client finds it in
its text tables by the definition, as
[Text Tables](../content/README.md#text-tables) describes. A source with both
texts or with neither is rejected in both directions. `QuestDropInCorpse`
names its Mob by `SourceActorDefinitionId` in the same way.

### Corpse Sections

A corpse view section may have zero slots: `SectionSlotCapacity` may be 0,
because a live Mob corpse carries only general loot and its equipment and Bag
sections are empty, and a fully looted live Mob corpse has no general slots
left. Carried weight and carry capacity are unitless integers.

### Corpse Presence Facing

Every `CorpsePresence` carries `YawDegrees`, the facing of whoever left the
corpse around the vertical axis. The worker takes it from the rotation it stores
with a player corpse, a turn around Y that the death request builds from the
character's yaw, so the client lays the body of a player corpse down as it fell.
A live and a durable Mob corpse both carry the facing its Mob had when it died.

The presentation key tells the client what to show. A player corpse sends
`corpse.remains` for the backward fall or `corpse.remains.forward` for the
forward fall. The corpse keeps the pose even after the player respawns.
A Mob corpse sends
`corpse.` followed by its Mob's presentation archetype, such as
`corpse.mob.feral_wolf` for `mob.feral_wolf`, which the client shows as the
model of that archetype's prefab lying dead; `WorldActorCorpseRules` builds the
key, and a Mob whose archetype does not start with `mob.` sends `corpse.mob`. A
key whose archetype has no model, and `corpse.mob`, keep the generic capsule.
The keys are content, not protocol, so a new Mob model needs no new protocol
version. The keys that GameService accepts are listed in
[Corpse Interaction](SERVICE_FEATURES.md#corpse-interaction).

### Corpse Loot Into Equipment

`CorpseInteractionKind.LootToEquipment` (11) carries the whole corpse item
(`ItemInstanceId`, `ExpectedItemRevision`), the variant field `EquipmentSlotId`,
and, as the `TargetItemInstanceId` group, the item the character had equipped in
that slot when the client looked, or no target for an empty slot. The
hand-written rule rejects a target equal to the looted item. How GameService
places the item is in
[Equipment](INVENTORY_AND_DEATH_LOOT_DESIGN.md#equipment).

A corpse Bag with contents also loots into equipment: with no target it takes
the empty Bag slot together with whatever it holds. An occupied Bag slot needs
`SwapBag`, and an empty corpse Bag loots into an empty container slot through
`LootItem`.

### Corpse Loot All

`CorpseInteractionKind.LootAll` (12) carries only the operation, the corpse, and
`ExpectedCorpseRevision`, which must equal the corpse's revision when the worker
handles it, so a corpse that changed answers `item_state_conflict` with a
refresh. GameService plans every destination as
[Loot All](INVENTORY_AND_DEATH_LOOT_DESIGN.md#loot-all) defines and takes
everything that fits in one transaction. The result, the committed change, and
the corpse view follow as for any corpse mutation; a Loot all that changes more
than one `OwnerItemStateChanged` can describe makes the client reload its
inventory.

### Corpse View Closures

`CorpseViewClosed` (19) names why a view ended with a stable code and a message.
The hand-written `RealtimeCorpseViewClosureCodes` holds the codes the worker
sends itself: `corpse_view_closed`, `corpse_emptied`, `corpse_expired`,
`corpse_invalidated`, and `corpse_not_found`. A view also closes with
`combat_character_dead` when its viewer dies, and with the code of a rejection
that ends it, such as `wrong_simulation_worker`. The meanings are in
[Realtime Codes](SERVICE_FEATURES.md#realtime-codes).

## World Actor Messages

The world actor messages keep actor visibility apart from interaction state:

- `WorldActorSpawn` (20), `WorldActorState` (21), and `WorldActorDespawn` (22)
  carry the actor's runtime and network identity, its definition and spawn ids,
  kind, faction, disposition, level, aggression, presentation
  archetype, state and interaction revisions, active flag, position, facing,
  activity tier, and interaction bounds; the spawn also carries the tick of its
  pose and whether a Mob walks, as
  [World Actor Spawn Pose](#world-actor-spawn-pose) describes. A state update
  goes out only when replicated state changes, and a resource node's available
  or depleted state reuses `IsActive`. A viewer beyond the detail radius gets
  only the newest state, once a second, except a change of `IsActive`, as
  [Detail Radius](SERVICE_FEATURES.md#detail-radius) describes.
- `WorldInteractionIntent` (23) opens, closes, or acts on an interaction. Every
  intent carries an operation id, the simulation session, the interaction
  session, the target kind, entity id, and runtime id, and the expected target
  revision. A `CapabilityAction` also carries the capability id, kind, and
  expected revision, the action, and the action's fields.
- `WorldInteractionOpened` (24) carries the interaction session, the target, the
  capability summary revision, and the player-specific capability summary: every
  `WorldActorCapability` with its id, kind, `ProfileId`, availability, and
  revision. `ProfileId` names the item catalog vendor profile
  of a `Vendor` capability, the resource profile of a `Gathering` capability,
  and is empty for every other kind.
- `WorldInteractionResult` (25) correlates an operation by id and carries the
  target and item-state revisions, a `NoticeCode`, the message arguments, and
  an `Error` on failure. The notice code names the text for a committed
  operation, such as `vendor_purchased`, and is empty when nothing needs
  saying; a failed result has none. The arguments belong to the notice of a
  committed operation or to the error of a failed one.
  `WorldInteractionClosed` (26) names a server-initiated closure with a stable
  code and a message.

Strings and lists are bounded. Large future capability state must use explicit
chunking or a focused service read rather than an oversized actor packet.

No world actor message carries player-facing text. An actor's name and examine
text and the name and menu verb of each capability are in the client's text
tables, and the client finds them by the actor definition id and the capability
id that these messages carry, as
[Text Tables](../content/README.md#text-tables) describes.

### World Actor Spawns And Menu Options

`WorldActorSpawn` ends with `MenuOptions` for the client's right-click world
menu: up to `MaximumWorldActorCapabilities` (16) `WorldActorMenuOption` structs
with distinct `CapabilityId` values, in the actor's authored capability order.
Each option names a capability and its `WorldActorCapabilityKind`. The spawn
carries no availability, revision, or profile: those stay in the
player-specific capability summary of `WorldInteractionOpened`.

### World Actor Level And Aggression

`WorldActorSpawn` carries what a Mob's nameplate shows besides its name and
health. `Level` is a `u16` of at most `MaximumWorldActorLevel` (10,000), the
Mob's authored level, and 0 for an NPC or resource node.
`WorldActorAggression` is `Aggressive` for a Mob that attacks the players it
detects, `Defensive` for one that retaliates, `Passive` for one that flees
when attacked, and `None` for an actor without a brain. Both are static for the actor's lifetime, so a changed
value without a despawn is an identity conflict. The level limit is public, and
`WorldActorCombatRules.MaximumLevel` in WorldData must fit it.

### World Actor Spawn Pose

Since protocol 45 `WorldActorSpawn` says what a client cannot know about a Mob
that comes into view while it walks. After `ActivityTier` it carries:

- `PoseTick` (`u32`): the server tick at which the worker read the pose, as
  `EntitySpawn.ServerTick` does for a player. It need not be a tick that a
  snapshot names: the interest refresh sends its spawns on the tick before a
  snapshot tick.
- `IsMoving` (`bool`): whether the Mob walks at that tick, so its pose is not a
  rest pose. The hand-written rule accepts it only for an active Mob; an NPC, a
  resource node, and a hidden Mob send false.

A spawn that walks starts the Mob from its pose as a first state that says
nothing about standing, as
[Mob Movement](UNITY_CLIENT_ARCHITECTURE.md#mob-movement) describes; any other
spawn pose is a rest pose. `WorldActorState` carries neither, because a client
takes every newer state as a rest pose.

### Capability Actions

A `WorldInteractionIntent` of kind `CapabilityAction` carries a
`CapabilityActionKind`: `None` (0) opens the capability, `ApplyInsurance` (1)
and `RemoveInsurance` (2) are the insurance actions, `VendorPurchase` (5),
`VendorSale` (6), and `StartGathering` (7) trade and gather, and `AcceptQuest`
(3), `RegrantQuestItems` (8), `TalkToQuestNpc` (9), `DeliverQuestItems` (10),
and `TurnInQuest` (11) are the actions of a `Quests` (11) capability. The action
also carries the expected character revision, an item, a destination,
`OfferDefinitionId`, `Quantity`, `ExpectedPrice`, `QuestId`,
`QuestObjectiveId`, and `RewardChoiceDefinitionId`. The `QuestOffer` (3) and
`QuestTurnIn` (4) capability kinds and the `AbandonQuest` (4) action that came
before quest content are retired, so those values stay unused. With every text
at its limit the intent can exceed the packet limit, so it sets
`runtimeSizeCheck`; content identifiers are ASCII and always fit. The
hand-written rules accept only the fields each action uses:

- `VendorPurchase` targets a `Vendor` capability and needs an offer definition,
  a quantity of at least 1, and an expected price of 0 or more, with no item and
  no destination.
- `VendorSale` targets a `Vendor` capability and needs an item, a quantity of
  at least 1, and an expected price, with no offer definition and no
  destination.
- `StartGathering` targets a `Gathering` capability and carries no character
  revision, item, destination, or vendor terms.
- A quest action targets a `Quests` capability and names its quest, with no
  character revision, item, destination, or vendor terms, because GameService
  places and takes the items. `TalkToQuestNpc` and `DeliverQuestItems` also name
  the objective, `TurnInQuest` may name a reward choice, and the other quest
  actions name neither. Every other action carries no quest fields.

The expected price is the total the player was shown; GameService rejects a
different current price with `vendor_price_changed`.

### Gathering State

`GatheringState` (28) reports gathering at a resource node to the gathering
player, keyed by the interaction session and the node's entity and runtime id.
Its `Kind` is `Started` with the cycle time in milliseconds, `Yielded` with the
cycle time, the yield definition and quantity, and the item-state revision
after the yield, or `Stopped` with a stable code, a message, and the message
arguments of the code, which name the tool kind when the tool is missing. A `Yielded` or
`Stopped` can arrive after the interaction closed, and a `Yielded` even after
`Stopped`, because a cycle that was already in flight still completes. The
worker always sends the `Yielded` of a committed cycle, so the client learns the
item-state revision that holds the yield.

## Parties

- `PartyIntent` (60) carries the action and a nonzero id. `Invite` names a
  visible entity. `Accept` and `Decline` name an invitation. `Leave` names
  the sender's seat. `Remove` and `Promote` name another member's seat.
  `Roll` and `Pass` name the open loot roll, independent of membership.
  A new membership gets a fresh seat id, even for the same character.
- `PartyState` (61) replaces the roster at a newer revision in this session.
  It carries the leader's seat id and up to four seats in join order, each
  with its seat, character and entity ids, name, level, current and maximum
  health and mana, death and connection flags. Entity zero means the body
  has gone. An empty roster clears membership. A disconnected member can
  still have a body. The roster grants no visibility of entities.
- `PartyInvitation` (62) names the offer id and inviting character. Id zero
  with an empty name withdraws it. `PartyNotice` (63) carries a bounded
  outcome code for local display. Only the roster changes membership.
- `PartyLootRoll` (64) identifies one stack by roll id, definition id and
  quantity. `Open` includes the remaining seconds, up to 30. `Answered`
  closes the local prompt. `Won` and `Lost` settle it. A rejoining player
  receives only unanswered, unexpired choices.
- These messages can arrive before world spawns and independently of combat
  and leave traffic. The client clears party state when its session ends.

## Chat

- `ChatSend` (65) carries a nonzero client operation id, `Say`, `Party` or
  `Shard`, and plain text. The wire allows 400 UTF-16 units within the packet
  limit. The worker applies the [text rules](SOCIAL_SYSTEM_DESIGN.md#text-rules).
- `ChatMessage` (66) carries a server message GUID, channel, sender entity
  id, server name and normalized text. It is the only echo to the author.
- `ChatResult` (67) identifies the request, its outcome and any mute deadline
  in UTC Unix seconds. A zero operation id denotes a filter or mute notice.
  `Sent` acknowledges acceptance and may precede the queued echo.
- `ChatSilence` (68) carries a delivered message reference and a pending
  character name. With an empty name it silences the sender, or clears
  session silences for the empty GUID. A nonempty name requests temporary
  suppression while an account block propagates. The worker resolves the
  sender from evidence or a matching local character, with no lookup
  response. No account id travels on these messages.

## Combat

- `CombatIntent` (29) selects the attack target with `AttackTarget` and a target
  entity id of at least 1, or clears it with `ClearTarget` and no target.
  `CombatIntentResult` (30) answers it with the target afterwards and, on
  failure, one of the stable codes in `RealtimeCombatErrorCodes`.
- `CombatantState` (31) carries the health, maximum health, life state
  (`Alive`, `Dead`, or `Evading`), combat flag, attack target,
  `TaggedByEntityId`, health regeneration, `TagIncludesViewer` and
  `FallsForward` with a revision that only grows. `FallsForward` is true
  only for a dead player assigned a forward fall. It stays fixed until
  respawn. The id names the first attacker or is zero.
  The flag reports membership in the original tag, independent of current
  party and distance. It follows every `EntitySpawn` and `WorldActorSpawn` of a
  combatant, so a client never shows a combatant without health. A dead
  combatant has 0 health, no target, and no regeneration, and nobody targets or
  tags itself. A viewer beyond the detail radius gets only the newest state,
  once a second, except a change of the life state, so a client cannot count
  on seeing every revision, as
  [Detail Radius](SERVICE_FEATURES.md#detail-radius) describes.
  - Since protocol 44 the state describes the health between states:
    `HealthRegenerationAmount` (i32, at least 0) is the health the combatant
    gains at `HealthRegenerationTick` (u32, a server tick) and again every
    second after it, up to `MaximumHealth`, while the state stands. Without a
    regeneration both are 0; the hand-written rule rejects a tick without an
    amount, and tick 0 with an amount is a tick like any other after the
    server tick wrapped.
  - `RealtimeCombatHealth.At(state, serverTick, tickRateHz)` is the one rule
    that every receiver follows: the state's `Health` plus the amount for every
    step whose tick `serverTick` reached, one step every `tickRateHz` ticks,
    capped at the maximum; the state's own health when the amount is 0, the
    combatant is not alive, or the tick rate is not positive. It compares ticks
    across the wrap like the worker. The client reads no combat rule for it, so
    a later rate per combatant needs no client change.
- `CombatEventBatch` (32) carries the events of one server tick that involve a
  combatant the recipient sees within the detail radius or controls, and the
  deaths of every combatant it sees, in simulation order. A recipient can
  therefore get an attack's release or hit without its start, or a start
  without its release, when the attacker crosses the detail radius. Every
  `CombatEvent` has a kind, source, target, `Tick`, damage, damage type, health
  afterwards, attack style, attack hand, and outcome; unused fields are 0,
  except the attack hand, which is at least `MainHand`. More than
  `MaximumCombatEventsPerBatch` (32) events, or more than fit in one packet,
  split into several batches; since the ability id can make a batch exceed the
  packet limit, the message sets `runtimeSizeCheck`, and
  `RealtimeProtocol.CombatEventBatchEntrySize` and
  `CombatEventBatchEmptyPacketSize` let the worker split by size.
  - `AttackStarted` (4) names the attacker, the target, the attack style, and in
    `Tick` the server tick at which the attack releases. Every client that sees
    the attacker plays its attack clip from it, timed so the clip strikes or
    looses at that tick.
  - `AttackReleased` (1) names the attack style and in `Tick` the impact tick. A
    Mob's bite releases at once, with `AttackReleased` alone.
  - `AttackCancelled` (5) names the attacker, the target, and the attack style of
    an attack that ended in its windup, with `Tick` 0.
  - `Hit` (2) carries the damage, the damage type, and the health afterwards,
    and `Died` (3) the killer, or 0 when none is known.
  - `Outcome` is a `bits8` of how a hit went: `Critical` (1), `Blocked` (2),
    and `Dodged` (4); a decoder rejects any other bit. Only a `Hit` has an
    outcome. A dodged hit has damage 0, the target's unchanged health, and no
    other bit; any other hit has damage of at least 1 and may be critical,
    blocked, or both. The hand-written `SatisfiesRules` overload enforces both
    rules.
  - `AttackStyle` is a `CombatAttackStyle` of `Melee` (1), `Ranged` (2), or
    `Magic` (3): the combat style of a started, released, or cancelled attack,
    which selects how a client draws it, such as an arrow or a magic bolt, and
    `Melee` for every other kind.
  - Since protocol 52, `AbilityStarted` (6), `AbilityReleased` (7), and
    `AbilityCancelled` (8) tell of an ability, and `AbilityId`, the last field,
    names it: the ability's catalog id of up to `MaximumDefinitionIdLength`
    characters for exactly these three kinds and empty for every other, written
    as a present flag and the text, so an event without it costs one byte. An
    ability event names the caster as its source, at least 1, and as its target
    the entity the ability is used on, the caster itself for an ability on
    itself; `Tick` is the release tick for `AbilityStarted`, the tick at which
    the ability's effects land for `AbilityReleased`, like the impact tick of
    `AttackReleased`: the release tick for an ability that hits at once and the
    release tick plus the flight for one whose projectile flies, so a client
    draws the flight up to it; and 0 for `AbilityCancelled`. Its
    `AttackStyle` is the ability's combat style, `Melee` for an ability without
    one, its hand `MainHand`, and its damage, damage type, health afterwards, and
    outcome are 0, `Normal`, 0, and none; the damage comes as a normal `Hit`
    after it, and the healing as `Healed`. An instant ability sends only `AbilityReleased`; an ability with
    a cast time sends `AbilityStarted` when its cast starts and then either
    `AbilityReleased` in its release tick or `AbilityCancelled` when the cast
    ends before it. The hand-written `SatisfiesRules` overload enforces these
    rules.
  - Since protocol 55, `Healed` (9) tells of a heal that landed: the healer as
    its source, at least 1, the healed combatant as its target, which may be
    the healer itself, in `Damage` the health actually restored, at least 0 and
    0 for a combatant on full health, and in `HealthAfter` its health
    afterwards, at least 1. Its `Tick` is 0, its damage type `Normal`, its
    attack style `Melee`, its hand `MainHand`, and it has no outcome and no
    ability id: a heal is never critical, blocked, or dodged. It comes in the
    same tick as the `AbilityReleased` of the healing ability and after it, but
    not necessarily in the same batch. A recipient that
    died or left before the heal landed gets no event. The hand-written
    `SatisfiesRules` overload enforces these rules.
  - Since protocol 51, `AttackHand` follows `AttackStyle`: a
    `CombatAttackHand` of `MainHand` (1) or `OffHand` (2), the hand of a
    started, released, or cancelled attack, so a client plays the attack of a
    [dual wielder](GAME_DESIGN.md#dual-wield) with the right hand. `OffHand` is
    valid only with `Melee`, and a `Hit` or `Died` event always names
    `MainHand`; the hand-written `SatisfiesRules` overload enforces both rules,
    and a decoder rejects any other value.
- `OwnerCombatState` (33) goes to the owner only: its health and maximum health,
  its `Mana` and `MaximumMana`, the mana never above its maximum, its life
  state, the same `FallsForward` as observers receive in `CombatantState`,
  a `LifeSequence` that grows with every death and respawn, the respawn
  tick while dead, the target, the attack status, the next attack tick, the end
  of the equipment lockout or 0 without one, and the equipped arrow stack with
  the live arrow count, which already subtracts shots that are not committed
  yet. Conditions that change every tick are attack statuses (`Idle`,
  `Attacking`, `Moving`, `OutOfRange`, `LineOfSightBlocked`, `EquipmentLockout`,
  `WeaponMissing`, `AmmunitionMissing`, `AmmunitionIncompatible`, `Dead`, and
  `NotEnoughMana`), not errors. Only the owner learns its mana.
- `OwnerCharacterStats` (49) sends the owner its stat sheet: `Stats`, 1 to
  `MaximumCharacterStats` (32) `CharacterStat` structs, each a `StatId` of the
  stat catalog of up to `MaximumIdentifierLength` (128) characters, at most once
  per id, and a `Value` (i32) that may be negative: the maximum health and mana
  for Health and Mana, a chance in whole percent points within its highest value;
  and `GearPowerTenths` (i32), the character's Gear Power in tenths, the sum of
  the Gear Power of its equipped items, each once whatever its quantity, plus
  its ammunition with the weapon that fires it and a weapon in the off hand at
  its off-hand share, which may be negative. The worker lists every stat of the stat catalog in its order
  and sends the sheet after every `JoinAccepted`, also of a reconnect, and
  whenever a new committed item state changed the stats or the Gear Power, also
  of a dead character, whose gear went to its corpse. It leaves at the end of the
  combat phase together with the `OwnerCombatState` of the same tick, so an
  equip shows its new maximum health and its new stats together. A development
  bot, which is no combatant, and a player without a peer, such as a lingering
  body, get none; the next join sends it. The message can exceed the packet
  limit with every text at its limit, so it sets `runtimeSizeCheck`; the stat
  ids of the stat catalog are short and always fit. The client shows the sheet
  as it comes and computes no stat or Gear Power itself, as
  [Equipment Window Stats](UNITY_CLIENT_ARCHITECTURE.md#equipment-window-stats)
  describes.
- `AbilityIntent` (51) uses an ability: a non-empty `OperationId`, the
  `AbilityId` of the ability catalog, and the `TargetEntityId` it is used on, 0
  for none. It shares the per-peer budget of `CombatIntent`.
  `AbilityIntentResult` (52) answers every one whose peer is still there when
  the combat phase of the next tick takes it, when the global cooldown ends for
  one that waits for it, or at once a rate-limited one, with its `OperationId`,
  the `AbilityId`, `Succeeded`, and on failure an `Error` with one of the stable
  codes in `RealtimeAbilityErrorCodes`, or a target or character code of
  `RealtimeCombatErrorCodes`, as [Target-Based
  Combat](SERVICE_FEATURES.md#target-based-combat) lists them. The result
  carries no state: the cooldowns come with `OwnerAbilityState`.
- `OwnerAbilityState` (53) sends the owner its cooldowns: the `ServerTick` it
  describes, the `GlobalCooldownEndTick`, and `Cooldowns`, 0 to
  `MaximumAbilityCooldowns` (64) `AbilityCooldown` structs of an `AbilityId` and
  its `EndTick`, each id at most once and in ordinal order. Only running
  cooldowns are listed. A cooldown is over once the server tick reaches its end
  tick, compared across the wrap like every tick, so there is no 0 sentinel: a
  global cooldown that is not running ends at the state's own server tick. The
  worker sends it after every `JoinAccepted`, also of a reconnect, and after
  every use that started a cooldown, at the end of the combat phase with the
  `OwnerCombatState` of the same tick; a cooldown that ends sends nothing. The
  message can exceed the packet limit with every text at its limit, so it sets
  `runtimeSizeCheck`, and the worker leaves out the cooldowns that would not
  fit, as [Target-Based Combat](SERVICE_FEATURES.md#target-based-combat)
  describes. `ConsumableCooldowns` follows, 0 to
  `MaximumConsumableCooldowns` (16) `ConsumableCooldown` structs of a cooldown
  `Group` of up to 64 characters and its `EndTick`, by the same rules: each
  group at most once, in ordinal order, only running ones, and sent with the
  ability cooldowns after a use that started one. The hand-written
  `SatisfiesRules` overload enforces both orders.
- `AbilityBarIntent` (54) asks to store the character's whole ability bar: a
  non-empty `OperationId` and `Slots`, exactly `AbilityBarSlotCount` (10)
  strings in slot order, each an `AbilityId` of up to
  `MaximumDefinitionIdLength` (128) characters or an empty string for an empty
  slot. An ability may stand in more than one slot. The bar is whole, so a
  change of one slot sends every slot. It has a per-peer budget of its own,
  two changes a second with a burst of four, and the worker keeps one change
  per simulation session in flight. `AbilityBarIntentResult` (55) answers every
  one with its `OperationId`, `Succeeded`, and on failure an `Error` with one of
  the codes in `RealtimeAbilityBarErrorCodes` (`ability_bar_invalid`,
  `ability_bar_unavailable`, `ability_bar_busy`, `ability_bar_rate_limited`),
  the worker's own `ability_bar_change_failed` and `game_service_unavailable`,
  or a code of a GameService call, as
  [Target-Based Combat](SERVICE_FEATURES.md#target-based-combat) lists them.
- `OwnerAbilityBar` (56) sends the owner its ability bar: `Slots`, the same ten
  strings as the intent. The worker sends it after every `JoinAccepted`, also of
  a reconnect, and after every stored change, before the change's
  `AbilityBarIntentResult`. A development bot gets the default bar too. With
  every slot at its longest id the messages exceed the packet limit, so they
  set `runtimeSizeCheck`, and `RealtimeProtocol.CanEncodeAbilityBarIntent` and
  `CanEncodeOwnerAbilityBar` let a sender check a bar first; the ids of the
  ability catalog are short and always fit.
- `ActionBarIntent` (57), `ActionBarIntentResult` (58), and `OwnerActionBar`
  (59) are the same three messages for the action bar: exactly
  `ActionBarSlotCount` (10) slots, each an item definition id of up to
  `MaximumDefinitionIdLength` (128) characters or an empty string. An item may
  stand in more than one slot. The intent has its own per-peer budget, two
  changes a second with a burst of four, and the worker keeps one action bar
  change per simulation session in flight beside one ability bar change. A
  refusal carries one of the codes in `RealtimeActionBarErrorCodes`
  (`action_bar_invalid`, `action_bar_unavailable`, `action_bar_busy`,
  `action_bar_rate_limited`), the worker's own `action_bar_change_failed` and
  `game_service_unavailable`, or a code of a GameService call. A character without a
  stored bar, and a development bot, gets an empty bar after its join. The
  messages set `runtimeSizeCheck`, with `RealtimeProtocol.CanEncodeActionBarIntent`
  and `CanEncodeOwnerActionBar` to check a bar first.

## Quest Messages

The Quests family carries the quest actions outside an interaction and the
changes of the owner's quest log, as [Quests](SERVICE_FEATURES.md#quests)
describes.

- `QuestIntent` (42) carries an operation id and a `QuestIntentKind` with the
  fields of its case: `Abandon` (1) and the Admin menu's development tools
  `AdminAccept` (2), `AdminCompleteStep` (4), `AdminMakeReady` (5),
  `AdminReset` (6), and `AdminResetChain` (7) name the quest,
  `AdminCompleteObjective` (3) the quest and the objective, and
  `AdminResetAll` (8) nothing. Only a worker with the admin tools carries out
  the Admin kinds.
- `QuestIntentResult` (43) echoes the operation id and kind and carries the
  item-state revision after the intent, and an `Error` when it failed.
- `QuestLogChanged` (44) lists every quest that one committed change of the
  owner touched, as the quest log holds it after the change: up to
  `MaximumQuestLogChanges` (8) distinct `QuestChange` structs, each with the
  quest, its current step as optional text, which is empty once the quest is no
  longer active, up to `MaximumQuestObjectives` (8) distinct
  `QuestObjectiveProgress` structs of the step's counted objectives with a
  progress from 0 to `MaximumQuestObjectiveProgress` (1,000), and the completion
  count. It also carries the operation that caused the change, or empty, the
  `PreviousQuestLogRevision` the change applies to, and the `QuestLogRevision`
  after it, which the hand-written rule requires to be higher. A change that
  one packet cannot list sets `ReloadRequired` and lists no quest, and the
  client then reads its quest log again; a quest without a step has no progress.
  The message can exceed the packet limit, so it sets `runtimeSizeCheck`, and
  `RealtimeProtocol.CanEncodeQuestLogChanged` lets the worker check a change.
  It goes out after the operation's `OwnerItemStateChanged` and
  `OwnerProgressionChanged` and before its result. A client whose quest log
  revision differs from the previous revision reads its quest log again instead
  of patching it.
- `QuestDropInCorpse` (45) tells the owner of a new Mob corpse about one quest
  item that the corpse holds for them: the corpse, the Mob's name of up to
  `MaximumCorpseSourceNameLength` (128) characters, the quest, the item
  definition, and a quantity of at least 1. The worker sends one for every
  quest drop once the corpse exists, live or durable, and none to an owner who
  is not connected; the corpse view shows the items as usual.

## Progression Messages

The Progression family carries the character's level and experience, which
GameService alone computes, as
[Character Progression](GAME_SERVICE_MODULES.md#character-progression)
describes; [Quests](SERVICE_FEATURES.md#quests) describes when the worker gets
them. The client never computes a level or an experience value itself.

- `OwnerProgressionChanged` (47) sends the owner its `Level`, a u16 of at least
  1; its `Experience` inside the level and the `ExperienceToNextLevel` that the
  level needs, both i64 of at least 0, where 0 needed means the highest level,
  at which experience stops; `HighestMobLevelWithoutExperience`, an i32 at or
  below which a Mob gives the character no experience, below 1 when every Mob
  gives some and the highest i32 at the highest level; the `ExperienceGained`
  of this change, at least 0; the `LevelsGained`, an i32 that an admin tool
  that lowered the level makes negative; and a `ProgressionChangeReason`:
  `Snapshot` (1), `MobKill` (2), `QuestReward` (3), or `Admin` (4). The worker
  sends a `Snapshot` with nothing gained after every `JoinAccepted`, also of a
  reconnect, with the progression it holds for the character, and none to a
  development bot. After an operation that GameService reports a progression
  for, it sends one when the change gained experience, changed the level, or
  differs from what it last sent, after the operation's `OwnerItemStateChanged`
  and before its `QuestLogChanged` and its result. A player without a peer, such
  as a lingering body, gets none; its next join sends the snapshot.
- `EntityLeveledUp` (48) tells a player that sees another player character in
  detail that it reached a higher level: the network entity and the level it
  reached, both at least 1. It goes to the character's viewers and never to its
  owner, which gets an `OwnerProgressionChanged`, and a viewer that sees the
  character out of detail gets none, now or later.

## Development Admin Tools

The Admin family carries the development tools of the Unity Admin menu (F3),
which only a SimulationWorker with `DevelopmentAdmin:Enabled` carries out, as
[Development Admin Tools](SERVICE_FEATURES.md#development-admin-tools)
describes.

- `AdminIntent` (39) carries an operation id and an `AdminIntentKind` with the
  fields of its case: `SetMovementSpeed` (1) with `SpeedPercent`, a u16 from
  `MinimumAdminSpeedPercent` (100) to `MaximumAdminSpeedPercent` (1000) of the
  World's walk speed; `Teleport` (2) with a finite `DestinationX`, `DestinationY`,
  and `DestinationZ`; `RestoreHealth` (3) with none; `SetInvulnerable` (4)
  with `Enabled`; `SetLevel` (5) with `Level`, a u16 from 1 to
  `MaximumAdminCharacterLevel` (10,000), above the highest level of the
  progression rules GameService refuses it; `GrantExperience` (6) with
  `Experience`, an i64 from 1 to 1,000,000,000; and, since protocol 53,
  `GrantCurrency` (7) with `Currency`, an i64 from 1 to 1,000,000,000, which
  GameService refuses when the balance would exceed its maximum. The worker
  carries out the first four itself and sends the level, the experience, and
  the currency to GameService.
- `AdminIntentResult` (40) echoes the operation id and kind, and carries an
  `Error` when it failed, such as `admin_tools_disabled` from a worker without
  the tools or GameService's refusal of a level, experience, or currency tool. A
  changed level or experience reaches the owner before it as an
  `OwnerProgressionChanged`, and a changed balance as an
  `OwnerItemStateChanged` with the intent's operation id.
- `AdminStateChanged` (41) sends the owner its `SpeedPercent`, in the same
  range, and `Invulnerable`. A worker with the tools sends it after every
  `JoinAccepted` and after every change of either, so a client that never
  receives one knows the tools are off. The client predicts with the walk speed
  it carries, through the shared `MovementSimulationSettings.WithWalkSpeedPercent`
  that the worker steps with, so the movement simulation revision stays the same.

## Versioning

The current worker speaks 64 and can also serve a client speaking 63. This
is the only exception to exact protocol matching. The worker advertises
`compatibleProtocolVersion` on registration and renewal. Both its advertisement
and the explicit pair in `RealtimeCompatibility` must agree. Absence of the
field keeps older workers exact. A future schema change requires reviewing
the wire differences and changing the tests before enabling another pair.

GameService returns the client's selected wire version in the endpoint and
persists it with the ticket. The proof covers this same version. The first
join fixes the version for that peer. The transport adapts the header before
strict decoding and emits replies, including disconnect data, in the peer's
version. Version 63 differs in three messages. In `SimulationSnapshot` its header has no
origin, and a record is 14 bytes, the `u32` id, x as `i24`, y as `i16`, z as
`i24`, and the pose in a `u16`, with the same precision. The worker rewrites a
chunk for such a client as one or two packets of at most 71 records, so its
players see the same movement at the old traffic. The snapshot budgets count such a
client's own bytes, so in a crowd it gets fewer records than others. In `CombatantState` every
number has its full width, 59 bytes in all. `EntityToolChanged` does not exist:
the worker sends such a client the whole look in `EntityAppearanceChanged`. The
worker copies shared packets before adapting them. The regular codecs still reject foreign versions.

A client must also implement the HTTP content check. Historical binaries
without `contentRevision` still need the one-time client update. There is no
automatic downgrade to an older worker or a version range based on age.

These checks apply to first joins and reconnects.

| What | Where it is | Who checks it, and when |
| --- | --- | --- |
| The realtime protocol version | `RealtimeProtocol.Version` in the client build; the worker reports it in its heartbeat and GameService stores it with the worker | GameService, when the join request names the client's version, before it issues a ticket; the client again with the placement, before it opens UDP |
| The simulation revision | `GameSimulationCompatibility.Revision` in the client build; the worker reports it in its heartbeat | The same two, and the client once more in the worker's `JoinAccepted` |
| The collision revision of the Shard's World | Baked into the active release or player collision data for that World. The worker reports its own in its heartbeat. | GameService requires the World id and matching collision revision before issuing a player ticket. The client checks the placement before opening UDP and checks the worker's `JoinAccepted` again. |
| The gameplay catalogs and client content set | The worker reports item, quest and ability revisions in its heartbeat. The client sends the set revision over HTTP. | GameService checks both before issuing a ticket, as [Client And Server Agreement](PROJECT_ARCHITECTURE.md#client-and-server-agreement) describes. No content revision travels over UDP. |

[Versions Of A Join](SERVICE_FEATURES.md#versions-of-a-join) defines the
HTTP fields, refusal codes and ticket behavior. The client presents
[version messages](GAME_FEATURES.md#version-messages) on CharacterSelect.
If the worker changes between placement and the UDP handshake, an
unsupported peer may be unable to decode the disconnect. A new join
checks the replacement worker's versions.

- Bump `protocol.version` for every change to the bytes on the wire or to what
  a peer accepts, including limits, enum values, and validation rules.
- Never reuse the id of a removed message or the value of a removed enum
  member.
- Give every new message type a golden vector, and handle every new
  server-to-client type in the Unity client and in `SimulationBotSession`, which
  every development and stress bot runs. The golden tests fail for a type
  without a vector, and `SimulationBotSessionTests` fails for a type the bots do
  not handle. Give every new client-to-server type a route in SimulationWorker,
  as [Registering A Realtime Feature](PROJECT_ARCHITECTURE.md#registering-a-realtime-feature)
  describes; `RealtimeFeatureRegistrationTests` fails for a type without one.
- The connection key changes only when the framing of the datagrams changes,
  such as the marker and seal of [Transport Security](#transport-security), so
  peers with incompatible framing fail at connection time. The reviewed
  wire pair uses the same framing.

`Schema~/realtime-protocol.lock.json` enforces the first rule. It records the
SHA-256 fingerprint of the wire contract of every version: the magic, the
connection key, the packet limits, the channel count, every limit value, and
for every message its id, direction, channel, delivery, field types and order,
value rules, presence, blank handling, variants, and whether a hand-written
rules overload takes part. Names, descriptions, and options that only shape the
C# API are left out, so a rename needs no new version. Generation fails when
the contract of a locked version changes, records a new entry when
`protocol.version` grows, and refuses a version below the newest locked one, so
a version number is never reused. The fingerprint cannot see inside a
hand-written `SatisfiesRules` overload, a hand-written array codec beyond its
size bounds, or the precision of the remote entity record: a change there that alters what a peer accepts or what a value means
needs a version bump by hand.

Content that travels as free text, such as player archetypes, corpse
presentation keys, error and closure codes, and despawn reasons, can grow
without a new version, as long as it fits the field's limit.

## Golden Tests

The golden cases pin the exact bytes of every message type and every accept or
reject decision of the current protocol version in both .NET and Unity. They are
described in [Backend Tests](../tests/README.md#realtime-protocol-goldens).
