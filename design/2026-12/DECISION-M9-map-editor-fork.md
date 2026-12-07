# M9: Planning keeps its map-editor copy (decision, #1253)

Status: proposed. Hex accepts or rejects it in a comment on #1253.

## Facts
- The package `@erichexter/map-editor` peers on `maplibre-gl` `^4.7.1`.
- Planning uses `maplibre-gl` 5.24.1. MapLibre 4.x has a critical XSS advisory, so Planning will not go back.
- Planning keeps `web/src/vendor/map-editor/`. Its changes are marked `PLANNING CHANGE`.
- PR #1222 (draft) already moves the four files that are identical to the package. The editor itself stays vendored.
- Tracking web is still on 4.x until airsoft-app PR #39 lands.

## Decision (Planning side)
Accept the fork for now, in writing. Planning does not install the package editor until the package:
1. peers on MapLibre 5.x and uses `canvasContextAttributes`;
2. has the `transformRequest` and `onMap` hooks and a slot for the trace panel;
3. ships the CSP build of MapLibre (Planning's CSP refuses the `blob:` worker);
4. has point and zone audiences and the unit list.

The vendored files then go in one PR.

## What guards the fork
`web/src/test/mapEditorFork.test.ts` fails if `maplibre-gl` goes back to 4.x or is unpinned.
It also fails if the editor uses the 4.x `preserveDrawingBuffer` option, which 5.x ignores.

## Left for others (not Planning work)
- airsoft-app: land PR #39, move the package to 5.x. Needs a Tracking-side change.
- Planning: swap the vendored editor for the package after those land.
