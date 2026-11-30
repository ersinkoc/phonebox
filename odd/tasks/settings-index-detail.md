# Settings: index and detail

Replaces the single long Settings page with a grouped index that stays on screen and one open setting at a time. Chosen direction: `03-index-detail` in `design/settings-reorg/`.

## Specs

S1. The left column lists every setting, grouped by area, and stays on screen while one setting is open. Areas and their order: Layout, Widgets & data, Connections, Device, AI agents, System.

S2. Selecting a setting in the index shows only that setting's card in the main column, under a breadcrumb `Area › Setting`.

S3. A filter box above the index narrows the index by setting name; it never hides the open setting.

S4. These routes keep their current behaviour, with every card of the section visible, because 27 UI specs and existing bookmarks use them: `#pages`, `#shortcuts`, `#rules`, `#webhooks`, `#general`, `#advanced`. In particular the user's exact words: «Ahora mismo esto es lo que tenemos en "settings"...La verdad es que es muy CAOTICO buscar algo ahi...Me puedes proponer alguna idea para reorganizar y ordenar todas estas opciones? Quiero que cambies la UI/UX y si puedes enseñarme alguna imagen de como quedaria antes de implementar cambios mucho mejor.» — the existing `#general` link must not regress.

S5. Save stays one global action for all settings (`PUT /api/settings`, `save()`), and the unsaved-changes state stays in the header.

S6. Index rows show a state label when the card has one obvious binding, so a closed setting still states whether it is configured. A card with no such binding shows no label.

S7. New interface strings use `data-i18n` keys added to the English catalogue in `android/app/src/main/assets/www/i18n.js`; a locale without the key keeps the English text.

S8. Below 900 px the index stacks above the content instead of taking a fixed column, and the existing `@media (pointer: coarse)` 44 px targets stay.

## Tasks

| ID | Spec | Route | Commit |
| --- | --- | --- | --- |
| T1 | S1-S5, S8 | RED spec `tools/ui-tests/settings-index.spec.js` | `test(settings): index and detail navigation` |
| T2 | S1-S5, S8 | shell: grouped index, routes, focus mode, breadcrumb, responsive | `feat(settings): grouped index with one setting open at a time` |
| T3 | S6, S7 | `data-area` and `data-status` on the general cards, status labels, i18n keys, docs | `feat(settings): area labels and per-setting state in the index` |

## Log

L1 (user): «Ahora mismo esto es lo que tenemos en "settings"...La verdad es que es muy CAOTICO buscar algo ahi...Me puedes proponer alguna idea para reorganizar y ordenar todas estas opciones? Quiero que cambies la UI/UX y si puedes enseñarme alguna imagen de como quedaria antes de implementar cambios mucho mejor.»

L2 (user, decision): chose direction `03 — Índice + detalle` over 01 and 02.

L3 (evidence): `agent/PhoneBox.Agent/settings.html` is 5053 lines; `#general` holds 35 cards from line 585 to 1092 and the rendered page is 14 292 px tall; the nav has 6 links (`:509-514`) and `route()` (`:5038`) only toggles sections. No search exists on the page.

L4 (evidence): 27 UI spec files open `/settings/#general` (41 occurrences) and assert on card ids such as `#mqttCard`; `#pages` appears 40 times. Any layout that hides cards at `#general` breaks them, so S4 keeps that route full.

L5 (evidence): missing i18n keys keep the English text (`i18n.js:11064`), so adding base keys only is enough for S7.

L6 (decision): the index is built at runtime from the DOM plus a `data-area` attribute on each card, so a new card is one attribute away and no second hand-written list of 38 links can drift.

L7 (evidence): RED for T1/T2 — `npx playwright test settings-index.spec.js` in `tools/ui-tests`: 7 failed, 1 passed (the Save guard). GREEN after T2: 8 passed. RED for T3 status labels: 2 failed with `unexpected value ""`. GREEN after T3: 11 passed in 5.9 s.

L8 (decision): the `#s/<area>` route opens the area's first card, and `#s/layout` is not a card area, so it opens the Pages editor; the six old hashes keep their full-section behaviour, which is what S4 asks for.

L9 (evidence): `data-area` assigned to all 35 cards — data 7, connections 6, device 9, ai 7, system 6; 18 cards also carry a `data-status` path taken from a binding that already exists in that card.

L10 (docs): `docs/GUIDE.md` gained one paragraph under "Layout editor & settings" naming the index, the filter, the `#s/device/night` style link and the unchanged `#general`. `docs/screenshots/settings-editor.png` still shows the old page and is not regenerated here.

L11 (evidence): first full-suite run after T2/T3 — 964 passed, 6 failed, all of them in `i18n.spec.js` and `i18n-coverage.spec.js`, because ten new English keys had no translation in 24 dictionaries and the Vietnamese coverage check saw six English strings on the settings page. No behavioural test failed.

L12 (decision): every new string is translated in all 24 dictionaries (one entry per language in `i18n.js` or the matching `locale-<code>.js`) instead of weakening either i18n check. 13 keys shipped, each in its own namespace, because a status label ("Off" for a card) and a Wi-Fi state are different strings for a translator even when English happens to spell them the same; `s.area.layout`, `s.idx.clear` and `s.idx.off` therefore stay separate from `s.pages.layout`, `s.js.clear` and `s.wifi.off`.

L13 (evidence): the fallback test now deletes two keys from `STRINGS.de` at runtime before re-rendering, because the completeness rule makes a genuinely half-translated locale impossible to ship; the assertion it makes (English text, never a raw key) is unchanged.
