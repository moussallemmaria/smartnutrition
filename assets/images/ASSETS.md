# SmartNutrition image assets

Provisional FYP assets for the frontend redesign. **Do not claim Pinterest-sourced or third-party photography is licensed for commercial use.**

## Folder roles

| Folder | Purpose |
|---|---|
| `welcome/` | Archived welcome photography experiments |
| `food/` | Food photography for later feature screens — **not used on Welcome** |
| `recipes/` | Recipe imagery (empty until approved) |
| `illustrations/` | Archived illustration experiments (not current Welcome) |
| `reference/` | Design references only — **never render as in-app content** |

## Welcome visual (current)

**Butter Yellow + Minimal Glassmorphism** — no photograph, no illustration hero.

- Dominant background: `#FFF4C7` (Design System butter yellow)
- Content sits on one translucent warm-white glass surface (`GlassSurface`)
- Branding: pear mark + SmartNutrition + 18+
- No `expo-blur` dependency — translucent fill + border + soft shadow

Runtime: `src/app/index.js` + `src/components/GlassSurface.js`  
Tokens: `src/lib/welcomeUi.js`

## Design references

Outside repo (`fyp/`):

- `Smart Nutrition - Design System.html`
- `Smart%20Nutrition%20-%20Landing%20%26%20App%20Concept.html`

In-repo: `wwwroot/css/sn-design.css`, `src/theme.js`.

Glass treatment inspired by a subtle frosted panel reference — not a copy of another app’s internal screens.

## Archived / unused on Welcome

| Path | Note |
|---|---|
| `illustrations/welcome-nutrition-bowl.svg` | Previous illustration concept |
| `food/harvest-vegetable-flatlay.jpg` | Forbidden as Welcome hero |
| `food/spicy-tomato-burrata-rigatoni.jpg` | Promo text; not product chrome |
| `welcome/floating-salad-bowl*.jpg` | Retired floating-ingredient concept |

## Rules

1. Welcome must not render food photographs, floating collages, or multi-pastel photo washes.
2. Keep provisional licensing notes for any third-party photos used on other screens later.
