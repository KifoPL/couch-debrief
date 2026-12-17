# Motion recipes (Avalonia)

Motion should make an action feel *answered*: the thing you touched reacts at once, the result settles
into place, nothing bounces for attention. Short, physical, quiet. Animate only `Opacity` and
`RenderTransform`, with `Transitions` on the control or style (`DoubleTransition`,
`TransformOperationsTransition`) or a `KeyFrame` `Animation` for one-off moments.

| Moment | Recipe |
|---|---|
| Press | buttons already react through the Fluent theme; do not add more |
| Pending | swap the label for a progress ring only after 180 ms, so fast actions don't flicker |
| Success | the result fades in over 200 ms; at most one moment of delight per flow (a John mood change counts) |
| Error | no shake; the inline message fades in over 240 ms |
| Item appears | fade + rise 8 px (`translateY(8px)` → `none`), 200 ms, `CubicEaseOut`; a list staggers at most 6 items, 30 ms apart |
| Item removed | fade out 160 ms, then remove |
| Panel or window section opens | fade + `scale(0.98)` → `scale(1)`, 200 ms |
| Number changes | old value fades out up, new one in from below, 200 ms |
| John changes mood | crossfade the two expressions, 240 ms; never animate his face mid-sentence |

Rules:

- Durations 80–440 ms. Nothing loops except a pending indicator. Never delay input or navigation.
- Motion never carries information on its own: every state also has text, icon or colour.
- Every state must read correctly with its animation removed; motion is polish on top, never the only cue.
