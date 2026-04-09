# Design System Specification: The Luminous Precision System

## 1. Overview & Creative North Star
**Creative North Star: "The Digital Curator"**

This design system moves beyond the utility of a standard OCR tool to create an experience that feels like an upscale digital editorial office. We are not just "extracting text"; we are illuminating data. The system utilizes the Windows 11 Fluent ecosystem—specifically Mica and Acrylic—not as mere backgrounds, but as structural materials that provide a sense of place and permanence.

To break the "standard utility" mold, we employ **intentional asymmetry**. While the navigation remains anchored, the content canvas uses varying card widths and "staggered" vertical alignments to guide the eye through the OCR process—from raw image to refined text—using a narrative flow rather than a rigid, repetitive grid.

---

## 2. Colors & Materiality
We leverage the depth of Windows 11's material palette to create a UI that feels woven into the OS, yet branded with a distinct "Electric Blue" soul.

### Material Strategy
- **Mica (Base Layer):** Used for the main application window. It subtly tints based on the user's desktop wallpaper, grounding the app in the user's personal environment.
- **Acrylic (Transient Layer):** Reserved for the `NavigationView` sidebar and flyout menus. This creates a "frosted" separation between navigation and the workspace.

### Color Roles (Material Design Convention)
*   **Primary (`#005FAA`):** The "Action" anchor. Used for primary buttons and active states.
*   **Primary Container (`#0078D4`):** The brand’s "Electric Blue." Use this for high-impact accents or hero states.
*   **Surface Tiers:** 
    *   `surface`: The base Mica layer.
    *   `surface_container_low`: Used for the main content area background.
    *   `surface_container_lowest`: Reserved for individual Cards to provide "pop."

### The "No-Line" Rule
**Explicit Instruction:** Do not use 1px solid borders to define sections. Layout boundaries must be established through:
1.  **Background Shifts:** A `surface_container_lowest` card sitting on a `surface_container_low` canvas.
2.  **Mica-to-Acrylic Transitions:** The material change itself acts as the boundary.

### The "Glass & Gradient" Rule
Standard flat colors lack soul. For primary CTAs (e.g., "Start OCR"), use a subtle linear gradient from `primary` to `primary_container`. For floating toolbars, apply a `surface_bright` color at 70% opacity with a `20px` backdrop blur to create a high-end glassmorphism effect.

---

## 3. Typography: Segoe UI Variable
Our typography is the bridge between technical precision and editorial elegance. We use the "Variable" axis of Segoe UI to ensure perfect weight scaling.

*   **Display-LG (3.5rem):** Used for empty-state "Welcome" messages. Optical weight: Semibold.
*   **Headline-MD (1.75rem):** Used for page titles (e.g., "Document Library").
*   **Title-SM (1rem):** Used for card headers. Provides an authoritative, "labeled" feel.
*   **Body-MD (0.875rem):** The workhorse for extracted OCR text. Set with a slightly increased line-height (1.5) for readability.
*   **Label-MD (0.75rem):** Used for metadata (Confidence scores, file sizes) in `on_surface_variant`.

---

## 4. Elevation & Depth
In this system, depth is a functional tool, not a decorative one.

### The Layering Principle
We stack "sheets" of information. 
- **Level 0:** Desktop Wallpaper (Visible through Mica).
- **Level 1:** `surface` (Application Frame).
- **Level 2:** `surface_container_low` (Work Area).
- **Level 3:** `surface_container_lowest` (Individual Cards).

### Ambient Shadows
When a card is hovered or an element is "picked up," use an ambient shadow:
- **X: 0, Y: 8, Blur: 32px.**
- **Color:** `on_surface` at 6% opacity.
This mimics the way light diffuses through frosted glass.

### The "Ghost Border" Fallback
If contrast ratios require a boundary (e.g., in Dark Mode), use a **Ghost Border**: `outline_variant` at 15% opacity. Never use a 100% opaque border.

---

## 5. Components

### Cards (The Core Unit)
- **Geometry:** `12px` (xl) corner radius.
- **Styling:** No borders. Background: `surface_container_lowest`. 
- **Interaction:** On hover, the card should lift using a `4px` vertical translation and the Ambient Shadow defined above.

### Navigation View (WPF-UI)
- **Material:** Acrylic.
- **Active State:** A `4px` vertical "pill" indicator using the `primary` color, placed 8px away from the left edge of the selection.

### Buttons
- **Primary:** Gradient fill (`primary` to `primary_container`), `8px` (DEFAULT) radius, white text.
- **Secondary:** Transparent background with a "Ghost Border."
- **Tertiary (Ghost):** No background or border; used for low-priority actions like "Clear All."

### Input Fields (OCR Search/Edit)
- **Style:** Bottom-line focus only. The field itself should be a `surface_container_high` fill with a `4px` top-corner radius. When focused, the bottom border animates to `primary` color at 2px thickness.

### Signature Component: The "Confidence Chip"
For OCR results, use **Chips** to show AI confidence.
- **High Confidence:** `secondary_container` background with `on_secondary_container` text.
- **Low Confidence:** `error_container` background with `on_error_container` text.
- **Shape:** Full pill (`9999px`).

---

## 6. Do’s and Don’ts

### Do:
*   **Do** use vertical whitespace (24px, 32px) instead of divider lines to separate content groups.
*   **Do** use Segoe UI Variable’s "Display" optical size for anything over 24pt.
*   **Do** allow the Mica material to breathe by keeping the center of the application uncluttered.

### Don’t:
*   **Don’t** use pure black (#000000) for shadows or text. Use the `on_surface` tokens.
*   **Don’t** use sharp 90-degree corners. Everything in the Fluent ecosystem must feel approachable and soft.
*   **Don’t** nest more than three levels of containers; it breaks the "editorial" clarity of the layout.