# Luminous Precision

Space behaves like air around a carefully cut object. Large, quiet content fields hold the eye while small floating instruments establish orientation. The composition is meticulously crafted: optical alignment, measured intervals, and rounded silhouettes make a complex workspace feel calm. Negative space is a working material, giving every action a clear place and every image room to breathe.

Glass unifies the workspace at 40% transparency (60% opacity), with fully opaque text and icons. Navigation, a dock, and transient controls gather reflected color at their edges; the content beneath them remains stable and readable. Cool pearl, pale glacier blue, and a restrained violet produce depth without competing for attention. Painstaking attention to highlights and shadow falloff should suggest physical thickness rather than a collection of translucent rectangles.

The visual rhythm moves from cinematic breadth to precise detail. A generous image anchors the experience, followed by compact controls, carefully grouped settings, and short labels. A clean humanist sans serif carries the interface; a quiet monospace marks measurements. This contrast should feel like the product of deep expertise, with no ornamental typography where immediate understanding matters.

Color is a signal used with restraint. A black primary accent (#000000) marks ordinary controls; red marks live transmission, warnings, and destructive actions; soft green means readiness. Every state has a word or recognizable symbol as well as color. Master-level execution is expressed through consistency: the same edge treatment, icon weight, selection behavior, and spacing recur across the smallest toggle and the largest sheet.

Motion should describe cause. A selected control settles, a sheet emerges from its context, and a successful action leaves a brief, readable acknowledgment. Reduced motion and reduced transparency preserve the same composition without visual tricks. The final work must feel meticulously crafted at rest as well as in use; its sophistication comes from the clarity of its relationships.

## Conceptual thread

The interface is a quiet directing desk overlooking a moving world. Framing corners, a four-angle rhythm, and a floating control dock subtly echo the act of selecting a viewpoint. The product working name is **Prism Studio**. The style is inspired by Apple's Liquid Glass material language, adapted to a Windows creator application rather than presented as a native Apple product.

## Prototype scope

All game imagery, performance values, sessions, connected accounts, and broadcast actions are simulated. The prototype performs no account authorization, file deletion, game launch, or streaming. The confirmed product requirement remains native 720p30 with local delay at most 500 ms; YouTube playback delay is allowed.

## Design references

- [Apple: Materials](https://developer.apple.com/design/human-interface-guidelines/materials) — glass for the navigation/control layer and legible content beneath.
- [Apple: Adopting Liquid Glass](https://developer.apple.com/documentation/TechnologyOverviews/adopting-liquid-glass) — adaptable appearance and accessibility.
- Anthropic canvas-design skill — design philosophy, visual composition, and a refined screen atlas.


## Appearance decision

Light mode only, per the user’s request. Cards, navigation, docks, fields, popovers, and dialogs use 40% transparent surfaces. No dark-mode controls or screens are included. Reduced transparency, reduced motion, and larger text remain available.
