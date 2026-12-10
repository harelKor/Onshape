---
name: new-feature
description: Write or change a custom FeatureScript feature in featurescript/, paste it into an Onshape Feature Studio through the in-app browser, then fix compile errors and test it. Use when asked to create, edit or publish a FeatureScript feature.
---

# New / changed FeatureScript feature

The main workflow is **write locally, paste once through the in-app browser**. It costs no API
calls. `push_feature_studio` (API) is the fallback; see the end of this file.

1. Start from `featurescript/template_feature.fs` (new) or the existing file (change).
   Follow the FeatureScript conventions in `CLAUDE.md`. Finish the whole file locally before
   touching Onshape. Never type or edit code key by key in Onshape's editor.
2. Ask where it lives: a Feature Studio URL in a `claude/` workspace, or the team's feature
   library document (that document must be listed in `guard.unguardedDocuments`).
   If the user has no Feature Studio yet, ask them to create an empty one and paste its URL.
3. Open the URL in the in-app browser (`mcp__Claude_Browser__*`; read the `built-in-browser`
   skill first). Before changing anything:
   - **Check the workspace.** The workspace or branch name Onshape shows must start with
     `claude/`, or the document must be in `guard.unguardedDocuments`. If not, stop. The
     browser has no write guard, so this check replaces the client's.
   - **Read the target's header**: the `FeatureScript NNNN;` line and the
     `import(path : "onshape/std/common.fs", version : "NNNN.0");` line(s) currently in the studio.
4. Build the paste copy in `.cache/paste/<file>.fs`: the local file with its header and std
   import versions replaced by the target's. The git file keeps its own header.
5. Ask the user to approve the paste, naming the document, workspace and Feature Studio tab.
   Then click into the editor, select all (Ctrl+A), put the paste copy on the clipboard and
   paste (Ctrl+V). Read the editor text back and confirm it matches the paste copy (line count,
   first and last lines). If the paste failed or came out mangled, undo (Ctrl+Z) and use the
   API fallback.
6. Read the compile result from the Feature Studio's error/notices panel (`get_page_text` or
   `find "error"`). For errors, fix the local file, rebuild the paste copy and paste again — at
   most 3 rounds, then show the user the remaining errors. Reserved words like `number`, `box`,
   `map` used as names are a common cause. Never report a clean compile you didn't see.
7. Test it in a part studio in a `claude/` workspace: insert the feature through the browser
   (or `add_feature` / `add_lighten_feature` when the geometry selection needs exact queries),
   check the feature status in the feature list, and take one screenshot of the result to check
   the geometry by eye. No `render` call needed.
8. For cross-document use, the user creates a version of the library document; update
   `featureLibrary.url` in `onshape.config.json` to that version URL (`/v/...`).
9. Commit the `.fs` file with a message describing the feature change. Don't commit
   `.cache/paste/`.

## API fallback

Use `push_feature_studio` (URL + file path, user approves) when the browser can't reach
Onshape, the user isn't signed in there, or the paste doesn't come through cleanly. It matches
the header and std versions itself and enforces the `claude/` guard. Its `compiled` field is the
compile result; `false` means errors whose text the API can't return — read them in the browser
or ask the user.
