# Afterglow design

How the control panel (`panel/index.html`), the website (`site/`) and the Home Assistant card look and behave. The base is
Linear's dark style: near-black surfaces, thin lines, one accent colour. The colour on the page should come from the lights.

## Colours

Defined once in `:root` of `panel/index.html`. Use the variables, not new values.

| Variable | Value | Use |
|---|---|---|
| `--canvas` | `#010102` | Page, and the inside of fields |
| `--s1` | `#0f1011` | Cards and buttons |
| `--s2` | `#141516` | Chosen or raised parts, open lists |
| `--line` / `--line2` | `#23252a` / `#34343a` | Borders / borders on hover and of raised parts |
| `--ink` | `#f7f8f8` | Headings and values |
| `--muted` | `#d0d6e0` | Labels and text |
| `--subtle` | `#8a8f98` | Hints |
| `--primary` | `#5e6ad2` | Main button, sliders, focus outline, current page |
| `--ok` | `#27a644` | The mode that is on, and "connected" |

Also: `#4ea7fc` for the small "addon" label, `#ff7b72` for problems, `#b42318` for buttons that delete.

## Type and spacing

- Inter, then the system font. 14 px text, 13 px labels, 12 px hints. Headings are 14 px in cards and 20 px in the guided setup.
- Weights 400, 500 and 600. Numbers that change use `tabular-nums`, so nothing jumps.
- Corners: 8 px for buttons and fields, 12 px for cards, 99 px for mode buttons. Gaps are multiples of 4; 16 px between and inside cards.

## Controls

- **Modes** are round buttons and only one is on. The one that is on has a green outline with a glow. Nothing else glows.
- **Up to five short options:** round buttons, as in Light, Pattern. **More, or long names:** a dropdown.
- **Dropdowns** are a normal `<select>`, 36 px high with a small arrow. Browsers that support `appearance: base-select` also show
  the open list in our style; others show their own. Do not rebuild it in JavaScript.
- **Colour wheel** (`colourWheel`): always visible in Light, and folds open under its row where there are several colours. Drag anywhere;
  the lights follow while you move. Angle is the colour, distance from the middle is how strong it is. Brightness is a separate slider.
  Never use `<input type="color">`: it opens a window that has to be closed.
- **Sliders** have the name on the left and the value on the right. Those for the light work while you move them.
- Hide a control that does nothing now, such as the colour when the pattern is Rainbow.
- No Save buttons for things you can see on the strip. Changes apply at once.

## Behaviour

- Send only the newest value while something is dragged (`newest`). Use `POST /api/mode` for the light: the board shows it at once
  and writes to flash after the changes stop.
- Another panel or Home Assistant can change things too. Follow those changes, but never replace a control someone is holding.
- Everything works with a keyboard, has a visible focus outline and a name for screen readers.
- Below 860 px everything is one column. On the Lights page the controls come right after the preview. Nothing scrolls sideways at 375 px.

## Words

Plain and short. Say what happens and what to do next: "Afterglow does not answer. Check that the board has power." British spelling
in the text people see (colour). No exclamation marks and no abbreviations that need explaining.

## Icon

`panel/icon.svg`: a dark screen with light around it. Do not recolour it or put text in it.
