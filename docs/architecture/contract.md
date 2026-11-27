# EMMA plugin contract (`emma:core@1.0.0`)

Status: **v1 contract agreed in principle** (phase 1; owner decisions in section 11).
Two small questions remain open (facets, rating scale). Nothing implements this yet.

Sources of truth, all under `src/EMMA.Contracts/`:

| File | What it defines |
| --- | --- |
| `wit/types.wit` | `node`, `prop`, `query`, filters, errors, paging |
| `wit/host.wit` | what a plugin may ask of the host (`http-fetch`, cache, settings, log, clock) |
| `wit/meta.wit` | `describe()` (kinds, filters, sorts, settings) and `health()` |
| `wit/catalog.wit` | `search`, `children`, `get` |
| `wit/assets.wit` | `resolve`, `read` |
| `wit/search-assist.wit` | the first **optional** extension (`suggest`, `enrich`) |
| `wit/world.wit` | worlds `plugin` (base) and `plugin-search-assist` |
| `plugin-manifest.schema.json` | the signed manifest (identity, trust, limits) |

Both worlds were validated with `wit-bindgen rust` (0.45) and the manifest patterns were
exercised against accept/reject cases. Run the same check after any edit:

```sh
cd src/EMMA.Contracts
wit-bindgen rust wit --world plugin --out-dir "$TMPDIR/p"
wit-bindgen rust wit --world plugin-search-assist --out-dir "$TMPDIR/s"
```

## 1. Why the old core needed constant additions

`main` modelled each media type as its own protocol: `PageProvider`, `VideoProvider`,
`/pipeline/paged`, `/pipeline/video`, separate progress records, SQL tables, download
branches and native exports. Adding audio would have touched 15 to 20 places. The same
accretion showed up inside types: an `Attributes` JSON string, `args-json`/`payload-json`
on every call, `uploader_groups` (a scanlation concept) inside the chapter model, and
`_v2`/`_v3` FFI exports.

The cause is one decision: **the contract described the shape of the media instead of the
shape of a tree of things.** Manga is media, then chapter, then page. Video is media, then
stream, then segment. Both are a tree that ends in bytes, and so is everything else EMMA
will aggregate.

## 2. The model in one paragraph

A plugin serves a **tree of nodes**. A node has a plugin-local `id`, an open-string `kind`,
a `title`, an optional `parent`, an optional `thumbnail` and typed `props`. The host reads
the tree with three calls (`search`, `children`, `get`). A leaf (or any node) is turned into
bytes with one call, `resolve(node, role)`, which returns one or more **assets**: a mime
type, a delivery (inline, remote URL with headers, or plugin-proxied) and typed props. A
plugin declares its kinds, the child kinds each may have, and the roles each can resolve in
`describe()`. That declaration is the schema, so generic clients navigate any plugin
without plugin-specific code.

```mermaid
flowchart LR
  subgraph Plugin [Wasm component]
    meta[meta.describe / health]
    catalog[catalog.search / children / get]
    assets[assets.resolve / read]
  end
  subgraph Host
    ports[Application ports]
    store[(nodes, progress, library)]
    fetch[shared fetch + cache]
  end
  Client -->|NodeRef + role| ports
  ports --> catalog
  ports --> assets
  ports --> store
  assets -->|remote url + headers| fetch
  Plugin -->|host.http-fetch, cache, setting, log, now-ms| Host
```

## 3. Design rules

1. **No media types in the contract.** `kind` is an open string. Nothing in the core
   switches on it. The only place a kind is interpreted is a client, through a profile.
2. **Identity belongs to the host.** Plugins only see and return plugin-local ids. The host
   owns the pair `NodeRef(pluginId, localId)`, so collisions between plugins are impossible
   and `main`'s `MediaId` / `SourceId` / `PluginId` / `ExternalId` confusion disappears.
   Canonical text form is `{pluginId}:{localId}`; plugin ids cannot contain `:` (the
   manifest pattern forbids it), so the first `:` always splits correctly.
3. **Records are frozen; growth goes through `props` and optional interfaces.** A WIT
   record cannot gain a field without breaking every compiled plugin. So the base contract
   is small, closed and rarely changes, and new data is carried by:
   - the `props` vocabulary (typed, no JSON escape hatch), and
   - **optional extension interfaces**, each in its own world that `include`s `plugin`.
4. **Bytes move by reference.** The preferred delivery is `remote(url, headers)`: the host
   fetches it, so bytes never cross the plugin boundary and one cache serves every plugin.
   `proxied(token)` plus `read` exists only for assets that only the plugin can read
   (signed requests, decryption). `inline` is for tiny payloads.
5. **The manifest is trust, `describe()` is truth.** Identity, limits, permissions and
   signature live in the signed manifest and are read before any code runs. What the plugin
   serves comes from the running code, so it cannot drift. The manifest's display-only
   `kinds` list is validated against `describe()` at install and load.
6. **The host is the plugin's whole world.** No filesystem, sockets or ambient clock are
   provided. Network, cache and settings are explicit host calls, gated by the manifest.

## 4. Kinds and profiles

`describe()` returns a `kind-info` per kind: its label, the child kinds allowed beneath it
(empty means leaf), and the asset roles it can resolve. `profile` optionally names a client
profile. A **profile** is a published vocabulary (kinds, roles, well-known props) that a
client can build a typed experience on. Profiles are documentation plus host-side
validation, not WIT. They cost nothing in the core.

`max-age-ms` is the kind's freshness: how long the host may serve what it stored about a node of
that kind (its `get` details and its listed children) before asking the plugin again. A site whose
counts, feeds and comments change under the user declares it; a catalog that rarely changes leaves
it out and keeps the copy until a refresh. `0` means always ask. The core only compares ages, so it
still never learns what a kind is.

### Well-known `emma.*` props

Keys starting `emma.` are reserved. Plugin-specific data uses the author's own prefix.

| Key | Type | Meaning |
| --- | --- | --- |
| `emma.synopsis` | text | Description |
| `emma.rating` | number | 0 to 10 |
| `emma.tags` | text-list | Genres and tags |
| `emma.language` | text | BCP 47 tag |
| `emma.ordinal` | number | Position label such as chapter 12.5 or episode 3 (display; order is the returned order) |
| `emma.released-ms` | timestamp-ms | Release or publish time |
| `emma.creators` | text-list | Authors, artists, directors |
| `emma.status` | text | `ongoing`, `completed`, `hiatus`, `cancelled` |
| `emma.groups` | text-list | Uploader or scanlation groups (this replaces `uploader_groups` in the core) |
| `emma.duration-ms` | integer | Playback length |
| `emma.reading-direction` | text | `ltr`, `rtl`, `vertical` |
| `emma.views` | integer | Play or view count |
| `emma.likes` | integer | Like or upvote count |
| `emma.subscribers` | integer | Followers of a creator or channel node |
| `emma.item-count` | integer | Children in a container (a playlist's videos), when known without listing them |
| `emma.live` | flag | The node is a live broadcast (as an asset prop it marks a live stream) |
| `emma.creator-ref` | text | Node id, in the same plugin, of the creator or channel of this node. Pairs with `emma.creators` (names). A client opens it with `get` |

Asset props: `emma.quality`, `emma.language`, `emma.label`, `emma.width`, `emma.height`, `emma.bitrate`,
`emma.live`, `emma.default`, `emma.drm.scheme`, `emma.drm.license-url`, `emma.duration-ms`, `emma.start-ms`
and `emma.end-ms`. The host checks their types on every asset (section 13).

### Profiles defined for v1

| Profile | Shape | Roles |
| --- | --- | --- |
| `emma.profile.paged@1` | container kinds (series, chapter) ending in leaf page nodes, children in reading order | `image` (mime `image/*`) |
| `emma.profile.video@1` | container kinds (series, season) ending in playable nodes | `stream` (an adaptive manifest or a direct file), optional `subtitle`, `audio`, `chapters` |
| `emma.profile.audio@1` | album or show ending in track nodes | `audio`, optional `chapters` |
| `emma.profile.text@1` | book or feed ending in article or chapter nodes | `text` (`text/html` or `text/markdown`) |

A client may present a video-profile node by what it carries, never by its kind name: a node that resolves `stream` is a
video (`emma.duration-ms`, `emma.views`, `emma.creators`, `emma.released-ms`, `emma.live`), a container with
`emma.subscribers` is a channel or creator, and any other container is a playlist (`emma.item-count`).

The first three are built (section 13 for video and audio); `text` is listed to prove the model needs no core
change and has no host support beyond reading `text` assets.

**Companions of a video.** Related videos and comments are not part of the contract's calls. A playable kind declares no
children (so the host asks it live, not from a stored listing), and `children(video)` may return *section nodes*: nodes
of a kind the plugin declares, each with the prop `emma.section` (text, an open string; clients know `related` and
`comments`). `children(section)` pages the items: `related` holds video nodes, `comments` holds nodes of a comment kind
with `emma.synopsis` (the text), `emma.creators`, `emma.released-ms`, `emma.likes`, and `emma.item-count` for replies,
which are the comment's own `children`. A client that does not know a section ignores it, and a plugin that has none
returns an empty page.

## 5. Capabilities, versioning and optional packs

- The **component's exports are authoritative**. The host instantiates the component and
  inspects its exports. The manifest's `contract` block is a declaration the host checks
  against reality, so there is no separate handshake or version negotiation to drift.
- Interface ids carry a **major** version (`emma:core/catalog@1`). Within a major version
  nothing breaks.
- **Optional features are interfaces outside the base world.** `search-assist` is the
  first and the template: a new interface, a new world that does `include plugin;`, its own
  version. A plugin opts in by targeting that world. The host works without it.
- Resulting growth rule: the base world is a major-version event to change. Everything else
  is an optional interface or a new `emma.*` prop.

Whether media-type behavior ever needs optional WIT interfaces was settled in phase 8 (section 11): video and audio
needed none.

## 6. Mapping from `main`

| `main` concept | New contract |
| --- | --- |
| `MediaMetadata`, `MediaSummary` | `node` (`kind` = series, `emma.synopsis`, `emma.rating`, `emma.tags`, ...) |
| `MediaType` enum (`Paged`/`Video`/`Audio`) | `kind` string plus an optional profile |
| `MediaChapter` (id, number, title, `uploader_groups`) | child `node` of kind `*.chapter`; `emma.ordinal`; `emma.groups` |
| `GetChapters` | `catalog.children(series, ...)` |
| `MediaPage` (id, index, `content_uri`) | leaf `node` of kind `*.page`; the URL is an asset |
| `GetPage`, `GetPages(start, count)`, `reached_end` | `children(chapter, {cursor, limit})`, then `resolve(page, "image")`; absent `next-cursor` is `reached_end` |
| `GetPageAsset`, `IPageAssetFetcherPort`, page asset cache | `resolve` returns `remote`; the host's shared fetch and cache path serves it |
| `StreamInfo` (`playlist_uri`, headers, cookies) | `asset` with `remote(url, headers)`; cookies are a `Cookie` header |
| `is_live`, `stream_type` | `emma.live`, and the manifest `mime` |
| `drm_protected`, `drm_scheme` | `emma.drm.scheme`, `emma.drm.license-url` |
| audio and subtitle tracks, default track ids | extra assets for roles `audio`/`subtitle`, told apart by `emma.language` and `emma.label`; `emma.default` |
| audio queue, chapter markers | the queue is the parent's `children`; a marker is an asset of role `chapters` with `emma.start-ms` (section 13) |
| `GetSegment` (bytes through gRPC or base64 JSON) | removed: the client player reads the adaptive manifest; plugin-only data uses `proxied` plus `read` (raw bytes) |
| `Search` (query only reaches the plugin) | `catalog.search(query)` with kinds, typed filters, sort, cursor |
| `SearchSuggestions`, `EnrichSearchItems` | optional `search-assist.suggest(filter-id, text, limit)` and `enrich`. Suggest completes one `lookup` filter and returns `choice`s (the value to send back plus a label), so a client can turn the typed text into a filter token. Title-text completion is gone: a plugin that wants it declares a lookup filter |
| manifest `SearchExperience.Filters` | `meta.describe().filters` (`filter-spec`), including ranges and lookups. A filter may carry an open-string `role` (`emma.filter.language`, `emma.filter.tag`, `emma.filter.demographic`, `emma.filter.status`, `emma.filter.maturity`, or the plugin's own) so a client presents the same idea the same way across plugins; the host never switches on it and a client falls back to the label |
| manifest `SearchExperience.Landing` | `catalog.children(none, ...)`: section nodes the client expands. Landing templates, titles and subtitles were UI decoration and are dropped (client concern) |
| manifest `Query.Additions` (prefix/suffix tokens) | ordinary filters |
| `GetCapabilities`, `PluginCapabilityProfile` enum | the component's exports plus `describe()`; no enum |
| `GetHealth` | `meta.health()` |
| `Capabilities.CpuBudgetMs/MemoryMb` | manifest `limits` |
| `Capabilities.Network`, `Permissions.Domains` | manifest `permissions.network` |
| `Permissions.Paths`, `Capabilities.FileSystem` | dropped: a Wasm plugin has no filesystem |
| `Capabilities.Cache` | manifest `permissions.cache` plus `host.cache-*` |
| `Protocol`, `Endpoint` | dropped; `transport` is `wasm` (reserved `process` for the deferred out-of-process mode) |
| WIT `invoke`, `args-json`, `payload-json`, `host-bridge.*-payload` | removed: typed calls only; the host-bridge is `host.http-fetch` |
| `IProgressPort` (paged and video pairs), history `position` | host-side `Progress` (section 8) |
| `DownloadJobRecord(ChapterId?, StreamId?)` | host-side generic job over `(NodeRef, role, hints)` (section 8) |

Dropped on purpose: handshake and version negotiation, the capability-profile enum, the
generic `invoke` escape hatch, per-type native exports, media-type fields in storage.

## 7. Worked examples

Each fits with no core change. The first two are `main`'s existing types; the third is a
type the old core could not express without new RPCs.

**Manga plugin** (`emma.profile.paged@1`)

```text
kinds:   manga            children [manga.chapter]
         manga.chapter    children [manga.page]            (roles: none)
         manga.page       children []   roles [image]
search("berserk")                    -> [node manga  id="b1"  title="Berserk"  props{emma.synopsis, emma.tags}]
children("b1")                       -> [node manga.chapter id="b1-c1" props{emma.ordinal 1, emma.groups [..]}, ...]
children("b1-c1", {limit 50})        -> [node manga.page id="b1-c1-p1", ...]   next-cursor present if more
resolve("b1-c1-p1", "image")         -> [asset image/jpeg remote(url, headers{Referer})]
```

**Video plugin** (`emma.profile.video@1`)

```text
kinds:   series  children [season]   |  season children [episode]  |  episode roles [stream, subtitle]
resolve("ep1", "stream", hints{emma.quality "1080p"})
  -> [asset application/vnd.apple.mpegurl remote(url, headers) props{emma.live false, emma.drm.scheme none}]
resolve("ep1", "subtitle") -> [asset text/vtt remote(..) props{emma.language "ja"}, asset text/vtt ... {"en", emma.default true}]
```

**Recipe plugin** (no profile; a kind that does not exist anywhere in EMMA)

```text
kinds:   recipe  children [recipe.step]   roles [image]
         recipe.step  children []  roles [text, image]
search("lasagna", kinds ["recipe"]) -> [node recipe id="r9" props{acme.servings 6, emma.duration-ms 5400000}]
children("r9")                      -> [node recipe.step ...]
resolve("r9-s2", "text")            -> [asset text/markdown inline(bytes)]
```

A generic client already lists, searches, shows props, tracks progress and downloads the
recipe; only a *rendering* of `recipe` needs new client code.

## 8. Host-side domain (not WIT)

These live in `EMMA.Domain` / `EMMA.Application` and are never seen by plugins.

- `NodeRef(PluginId, LocalId)`: the only node identity the host and clients use.
- `Progress(NodeRef, Locator{Unit, Value, Total?}, Completed, UpdatedAt)`. `Unit` is an open
  string (`page`, `ms`, `paragraph`). For paged media the progress node is the *chapter* with
  unit `page`; for video, the episode with unit `ms`. "Continue reading" for a series is a
  query for the most recently progressed descendant. This replaces the two typed progress
  records and the single `position REAL`.
- **History** is progress read two ways: per node (`progress.recent`) and per series
  (`progress.history`, `progress.series`). A *series* is the topmost node the host has cached
  above the progress (climbing `parent_local_id`), or the node itself when its parents are not
  cached; the host never asks what kind it is. Deleting a series deletes the progress of
  everything beneath it. The user can set how long history is kept (`emma.history`
  `retention_days`, default for ever); it is applied when the setting changes and whenever progress
  is recorded.
- `Library` entries and history reference `NodeRef` only. A user has named **libraries**
  (case-insensitive, 1 to 64 characters) and a node is saved in at most one of them, so saved or
  not is one fact and "move" changes which library holds it. The default library
  (`Default`) exists from the first time it is needed and cannot be deleted; deleting another
  library deletes its entries and nothing else. Searching saved nodes matches the cached title
  and never calls a plugin.
- **App settings** are small text choices the app asks the host to remember, per user, under a
  scope (`series:<ref>` for a series' sort order, say). They are not plugin settings (a plugin
  declares those). Scopes starting with `emma.` are the host's own and clients cannot write them.
- **Downloads** are a job over `(NodeRef, role, hint)`: the host walks `children` down to
  nodes whose kind declares the role, resolves each (the hint travels as `emma.quality`), and
  stores the first asset it is offered under a name derived from the leaf. One executor, no
  paged or video branch. A leaf is stored once however many jobs cover it, a stored leaf is
  served before the plugin is asked, and a job a killed process left running is queued again.
  What the executor never does is interpret the asset: a video stream that is a playlist of
  segments is not downloadable (the stream proxy of section 13 reads playlists to play them, and nothing yet reads one to
  store it), while a direct file or an audio track within the asset size limit (64 MiB) is.
- **Storage** (built in phase 3, SQLite with STRICT tables): `nodes` keyed `(plugin_id, local_id)`
  with `kind`, `title`, `parent_local_id`, `thumbnail` and `props` (typed JSON through a
  source-generated context); `progress` and `library` keyed by user plus the same pair (`library`
  also names the library the entry is in, with `libraries` holding the names); `app_settings` keyed
  by user, scope and key; `download_jobs` and `download_items` (the leaves each job stores). Migrations are scripts under `src/EMMA.Storage/Sql/`. There is no foreign key from user state to `nodes`: nodes are
  a cache that may be purged, while progress and library entries must survive that.
- **Caching** (SQLite plus a cache directory). Reads go through the stores before the plugin; only a miss or a
  refresh asks the plugin, and nothing expires by itself unless the plugin's kind declares a `max-age-ms`: then
  a node's details (`nodes.detailed_at`) or a listing (`node_listing_state.listed_at`) older than that are fetched
  again, and the expired copy is served only if the plugin cannot be reached. `nodes.detailed` is 1 for a row stored from the plugin's
  `get` and 0 for one seen in a listing or search (which may omit expensive props): `get` answers from rows with 1
  only. `node_listing_state` and `node_listings` hold a node's complete, ordered child listing, written in one
  transaction after every page was read, so a half-listed node is never served. Asset bytes (thumbnails and remote
  assets) live in the bounded cache (`BoundedAssetCache`): LRU, a memory tier in front of a disk tier, a maximum age.
  Each entry is written to disk when stored, and the `asset_cache` table indexes the files so the cache survives a
  restart; the directory is configurable (`cache_dir`) so an app can keep it in the OS cache location. Resolutions
  (what a plugin said a node resolves to for a role and hint) are kept in memory only, by `BoundedResolutionCache`
  (LRU, 512 entries by default): they may hold cookies and are short-lived. An entry lives five minutes, or until
  30 seconds before a link's stated expiry, and is kept only when every asset is a remote link or a proxied token
  (the contract keeps a token valid until the plugin says otherwise, and a dead one is `not-found`, which the host
  answers by resolving again and retrying once). Refreshing a node replaces its stored details and listing and drops
  its cached bytes and resolutions; closing or reloading a plugin drops the resolutions it gave.
- All timestamps come from an injected `IClock`; plugins use `host.now-ms`.

## 9. Limits the host enforces

A response that breaks a limit is rejected as `internal` and logged against the plugin.
The numbers are proposals to be fixed in phase 4.

| Item | Limit |
| --- | --- |
| node `id` | 512 UTF-8 bytes |
| `title` | 1024 UTF-8 bytes |
| props per node, key length | 64, 128 chars |
| nodes per page | 500 |
| cursor | 2048 bytes |
| inline asset | 1 MiB |
| nodes of an undeclared `kind` | rejected |

## 10. Risks, and how phase 5 settled them

Each was checked against the real host (`native/emma-wasm`, wasmtime 50) with a test that stays
in the suite.

1. **Optional export probing: works.** The host generates bindings for the base world only and
   finds `search-assist` through `get_export_index` on the instance. Plugins built for the base
   world and for `plugin-search-assist` both load, `suggest`/`enrich` return `unsupported` when
   the export is absent, and the probe works across patch versions too
   (`optional_search_assist_is_detected_and_used_when_present_and_unsupported_when_absent` in `tests/plugin.rs`, `PluginLoadingTests`).
2. **Semver matching of interface ids: works.** A plugin built against `emma:core@1.0.1` loads on
   a host built against `@1.0.0` (imports and exports both resolve by compatible version).
   The fixture `fixture-newer-patch` is built for this and tested on both sides.
3. **`host.http-fetch` blocks the guest: budgeted.** CPU is metered by epoch interruption in
   10 ms ticks; time spent inside a host call is added back, so waiting on the network does not
   spend the plugin's CPU budget. Every call has its own timeout and an overall wall-clock limit
   (`limits.callTimeoutMs`, default 60 s). Tested with a slow local server.
4. **Large `list<u8>` copies: bounded, not yet measured.** `read` returns its bytes in a separate
   binary buffer, not JSON, and a 5 MiB read round-trips intact. The numbers for real plugins
   come once more of them exist.
5. **Extension packs in separate WIT packages.** Unchanged: `search-assist` stays inside
   `emma:core` until a second independently versioned pack appears.
6. **WIT validation.** `wit-bindgen` and the wasmtime `bindgen!` macro both parse and type-check
   the files on every build, which has been enough. `wasm-tools component wit` is not wired in.

## 11. Decisions and open questions

Decided by the owner (2026-11-07):

1. **Media-type packs are profiles; WIT extensions are for behavior.** Section 6 shows every
   behavior in `main` fits `children` plus `resolve`, so `emma:paged` / `emma:video` WIT
   interfaces would have no functions to carry. Paged, video, audio and text are published
   profiles (vocabulary plus host validation). Optional WIT interfaces are reserved for new
   behavior, with `search-assist` as the working example. Revisit if a media type ever needs
   a call that `children`/`resolve` cannot express. **Phase 8 confirmed this** (2026-11-13): the video and audio packs
   are profiles, with typed props the host validates and a typed playback view the host builds. Nothing in streams,
   quality choice, subtitles, audio tracks, DRM, live or chapter markers needs a plugin call that `children` and
   `resolve` cannot make, so there is no `emma:video` or `emma:audio` WIT package and the vendored copies of the WIT
   did not change. The one candidate was a DRM `license` call, which has no client to use it (a client needs a CDM the
   player lacks); add it as an optional interface when one does.
2. **Settings and secrets stay in v1** (`host.setting`, `setting-spec`). Records are frozen,
   so adding them later would be a major version. In phase 5 (2026-11-07) the owner chose to
   extend the base contract while it is still unreleased, so settings are typed; see
   "Typed settings" below.
3. **`proxied` assets and `read` stay in v1**, as the escape for content only the plugin can
   read.
4. **Landing pages are `children(none)`**; plugin landing templates, titles and subtitles
   are dropped as a client concern.

Still open (small; defaults apply unless changed):

5. **Facets in search results.** Kept as an optional list in `node-page`. Drop if no plugin
   will provide them.
6. **Rating scale.** `emma.rating` is 0 to 10 as a number (`main` used a string).

## 12. Typed settings

`setting-spec` declares one user setting; the host renders a settings screen from
`plugin-info.categories` and `plugin-info.settings` and validates values against them
(`PluginInfoValidator`). Values reach the plugin as **text**, whatever the type:

| `setting-type` | Value |
| --- | --- |
| `text` | the text, at most `max-length` characters |
| `secret` | text the host stores encrypted, never logs, exports or shows back; read in clear through `host.setting` and nowhere else |
| `boolean` | `true` or `false` |
| `number` | decimal text with `.` as the separator |
| `duration` | whole milliseconds |
| `choice` | the chosen `choice.value` |
| `multi-choice` | zero or more `choice.value`s, read with `host.setting-values` (`host.setting` returns the first) |

`visible-when` hides a setting while another setting does not have a given value; hidden
settings are still readable by the plugin. `required` marks a setting the plugin cannot work
without. Defaults are text values in `default-values`.

### Where the values live

The host keeps the user's values in the `plugin_settings` table, one row per value, and passes the plugin a snapshot
when it is opened; a change closes the plugin so its next call reopens with the new values. What may be set is exactly
what the plugin declared: `PluginSettingsPipeline` checks every change against the `setting-spec` (type, choices, length,
`multi-choice` distinctness) before anything is stored, and a request is applied whole or not at all. Settings belong to
the install, not to a user, and a plugin's settings go when it is uninstalled but survive an upgrade.

A `secret` is stored encrypted (AES-256-GCM, `FileSecretBox`) under a random key in `<data>/secret.key`, with the plugin
and setting key as associated data so a ciphertext cannot be moved to another row. It is decrypted only to build the
plugin's snapshot, and no operation returns it: a client sees that it is set and nothing more. The key file is the one
thing that makes the secrets readable, so a backup of `emma.db` needs `secret.key` beside it; without the key a secret
reads as not set and the user is asked again. The key file protects against a copied database, not against someone who
can read the user's own files; keeping the key in the platform keychain is a later step.

## 13. Video and audio

Phase 8 built the `emma.profile.video@1` and `emma.profile.audio@1` profiles of section 4. There is no WIT for them
(section 11): a plugin serves a tree and resolves nodes, and the profile is the vocabulary below.

### Shape

```text
video:  series -> season -> episode     episode roles [stream, subtitle, audio, chapters]
audio:  album  -> track                 track   roles [audio, chapters]
```

Kinds and nesting are the plugin's; what makes a kind playable is the roles it declares. The host plans a node as
`stream` when its kind declares that role, otherwise as `audio`; a kind with neither has nothing to play.

| Role | Assets | Meaning |
| --- | --- | --- |
| `stream` | one or more | alternatives of the node's own video: an adaptive manifest (`application/vnd.apple.mpegurl`, `application/dash+xml`) or a direct file (`video/mp4`), told apart by `emma.quality`, `emma.width`, `emma.height`, `emma.bitrate` |
| `audio` | one or more | for an audio node, alternatives of its own audio (files, bitrates); for a video node, alternate tracks (dubs, commentary), told apart by `emma.language` and `emma.label` |
| `subtitle` | one per language | `text/vtt` and the like, by `emma.language`, `emma.label` |
| `chapters` | one per marker | `mime` `text/plain`, an empty `inline` payload; the marker is the props |

The hint of a resolve (`emma.quality`) is sent for the node's own media only. A plugin may ignore it.

### Props, as the host enforces them

| Key | Type | Notes |
| --- | --- | --- |
| `emma.quality` | text | a label to show and to send back as a hint, such as `1080p` |
| `emma.language` | text | a BCP 47 tag, 1 to 35 characters |
| `emma.label` | text | a name for a track or chapter, up to 256 characters |
| `emma.width`, `emma.height`, `emma.bitrate` | integer | pixels, bits per second; not negative |
| `emma.live` | flag | the stream has no end |
| `emma.default` | flag | the track to use when the user has not chosen |
| `emma.drm.scheme` | text | `widevine`, `fairplay`, `playready`, or `none`; absent means not protected |
| `emma.drm.license-url` | url | `http` or `https` |
| `emma.duration-ms` | integer | not negative |
| `emma.start-ms`, `emma.end-ms` | integer | a chapter's start (required for a marker) and end (optional, not before the start) |
| `emma.torrent.magnet` | url | a magnet link, on an asset of the `torrent` role that carries no `.torrent` |

A well-known key with a value of another type, or an impossible value, is a contract violation like any other: the
asset is rejected as `internal` and logged against the plugin, on every path that resolves (`assets.list`, a download,
a plan, a stream). Other keys are the plugin's own.

### Queue and chapters

A queue is not a concept of its own: it is the `children` of the node's parent, in order, which a client already
reads. A marker is an asset because assets are what a node resolves to and a marker needs only typed props; there is no
bytes to fetch.

### The playback plan

`PlaybackPipeline` (Application) turns a node into `PlaybackPlan`: the roles its kind declares, each resolved, with the
props read into typed `PlaybackTrack`s and `PlaybackChapter`s. It is exposed as `GET /v1/playback`, `playback.plan` and
`emma playback plan`. The node's own media is required; subtitles, alternate audio and chapters are optional, and one
that cannot be had (the plugin is down, or breaks the profile) leaves the list empty rather than failing the plan. A
plan never says where bytes live, only the `role` and `index` that open them.

DRM is reported, not handled: the host moves bytes and cannot decrypt, and `emma.drm.license-url` is for a client whose
player has a CDM. A client without one must refuse a protected track.

### The stream proxy

A player is given an address, not a node, and many streams cannot be played from where they live: they need the plugin's
headers or cookies, their segments are on another host, or only the plugin can read them. `StreamProxy` (Application)
is that address. `playback.open` and `POST /v1/playback/open` resolve one asset and register a **session**; the player
asks the host for its parts (`GET /v1/stream/{session}/{part}` over HTTP, a loopback server for an embedded app).

- **Part 0** is the asset itself. Anything else is registered when a playlist or manifest is rewritten, so a part is
  always something the host itself found in a document the plugin served.
- **HLS** (`#EXTM3U`): every address (variant, rendition, segment, key, map, part) is resolved against the playlist and
  replaced by the number of a part, a relative reference so no host or port is written into it. Addresses that are not
  on the web (`skd://` keys, `data:`) are left for the player. Low-latency blocking reload is not supported.
- **DASH** (an `MPD`): the manifest gets one `BaseURL` that the host serves as a directory, so everything that was
  relative (templates, `SegmentList`) is fetched from where the manifest's own directory (or its stated base) is,
  query string included; an absolute `BaseURL` further down is swapped the same way. The XML is read with DTDs refused.
  A `SegmentTemplate` whose `media` is itself an absolute address is not rewritten.
- **Torrents.** A plugin that has a torrent resolves an asset of the role `torrent` (media type
  `application/x-bittorrent`): a `.torrent` as `inline` or `remote` (fetched under the plugin's network permissions,
  at most 1 MiB), or a magnet link in `emma.torrent.magnet`. Nothing in the contract changes. When a torrent backend is
  connected (`TorrentPipeline`, `ITorrentBackendPort`; qBittorrent is the first), opening the asset hands the torrent to
  it, waits for a magnet's file list, picks the largest file, asks the backend to fetch it first and in order
  (sequential, first and last piece first, other files skipped), and serves it as a part-0 file. Reads come from the file
  on the host's disk while the backend is still writing it: a read waits until the pieces under it have arrived and
  never serves the zeros of a pre-allocated file, and a stall is waited out as buffering (a read gives up only after 10 minutes, so the player can
  seek elsewhere). A download job over a `torrent` leaf hands the torrent to the backend and follows it: bytes that stop
  arriving for 15 seconds put the job in `stalled`, and it returns to `running` when they resume. The leaf keeps a small
  `{"hash"}` record; the media stays in the backend's folder. The size is the final size, so players seek freely inside what has been downloaded. With no backend
  connected, opening fails with `unsupported`, which is how a client learns to hide the action (`torrents.status`
  says it up front). The backend must run on the same machine or share its disk (a folder mapping covers a different
  mount point); it does not serve bytes over its web API. The login is kept encrypted in the data directory's database
  and never leaves the host: a client can set it and see whether each secret is set, nothing more.
  TODO(rewrite): the handoff is a role and a prop convention, which keeps the contract unchanged for now. A formal
  optional WIT interface for torrenting (like `search-assist`) is the right home once the shape settles: it would let a
  plugin name the file to play instead of the host taking the largest, declare the capability instead of relying on a
  kind's roles, and report per-file progress. It is a contract change, so keep the vendored WIT copies in step.
- **Direct files** are passed through with byte ranges and not cached. A plugin-served file is read through `read` in
  1 MiB pieces as the player consumes it.
- **Segments** (whole pieces up to 32 MiB) are fetched once and kept in the asset cache, so a seek back or a second
  player costs no upstream request. A ranged request for a segment (ffmpeg sends `bytes=0-` for every one) is answered
  from the whole piece, so it does not keep the segment from being cached; one too big to keep is passed through with its
  range. Manifests are kept too, for repair, but fetched again on every request, because a live playlist changes.
- **Part addresses** are a number and the file extension of what they lead to (`2.ts`, `1.m3u8`): the number is all the
  host reads, but a strict HLS client such as plain ffmpeg refuses a segment address that does not end in a known extension.
- **Repair.** When a playlist cannot be fetched (the network dropped mid-playback, a player reloads a live playlist), the
  last copy is served cut down to what the cache still holds: a segment that is not cached is dropped and the gap marked
  `#EXT-X-DISCONTINUITY`, a master playlist keeps the variants that are cached, and a media playlist gets
  `#EXT-X-ENDLIST`, so the player plays what there is and stops instead of waiting. Keys and maps are never dropped.
  Starting a stream with no network is not covered: opening still resolves the node, which usually needs the plugin's
  upstream.
- **Headers and policy.** A fetch carries the headers of the asset that led to it, except `Authorization`, `Cookie` and
  `Proxy-Authorization` when it goes to a different host. Every hop of every fetch is checked against the plugin's
  network permissions, as for any remote asset.
- **A dead link** is resolved again, once, and only for part 0 and only when the plugin now answers differently.
- **Embedded apps.** The runtime starts a server on `127.0.0.1` on the first `playback.open`. It answers `GET` and
  `HEAD` with ranges and closes each connection after its answer; the address carries a random secret in its path and a
  request whose `Host` is not the server's own is refused, so a web page cannot reach it whatever it does with DNS.
  It stops with the handle.
- **Limits.** 32 sessions, six hours of disuse, 50,000 parts a session, 8 MiB per manifest. They are `StreamProxyOptions`.
