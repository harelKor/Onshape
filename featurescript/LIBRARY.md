# Orbit Features library — tab layout

Onshape document **Orbit Features**
(<https://orbit1690.onshape.com/documents/303f1db504253f0f95b74c94>), workspace `claude/autolighten`.
Tabs were renamed to plain FRC names and sorted into numbered folders on 2026-12-10.
Tab names changed on 2026-12-10. The local `.fs` files (Lighten Plate (Ribs), Engrave Part Number,
Rectangular Revolve) also have matching Feature Type Names; the other tabs still show their old
Feature Type Name in the feature list (their code is not in this repo).

| Folder | Tabs (old tab name in brackets) |
|---|---|
| *(top level)* | Tests |
| 1 - Gears, Pulleys & Belts | Gear (AutoGear V2), Sprocket (AutoSprocket), Belt (OrbitBeltGen), Pulley - HTD (WCP Profile) (AutoPulley-WCP Profile), Pulley - Round Belt (AutoPulley-RoundProfile), Pulley Blank (BasepartPulley), Gear Ratio (AutoRatio), Capstan Drum (CapstanRollers, `capstan_drum.fs`), Capstan Rope (CapstanRope, `capstan_rope.fs`) |
| 2 - Shafts, Spacers & Holes | Shaft (ShaftGen), Spacer (SpacerGen), Hex Bore Cut (HexCut), Resize Holes (ResizeHoles) |
| 3 - Plates & Lightening | Lighten Plate (Ribs) (OrbitLighten, `part_lighten.fs`), Corner Relief (Dogbone) (CornerRelief), Flange (AutoFlange), Flipped Fillet (FlippedFillet), Extrude Stock (StockExtruder) |
| 4 - Cut & Fill | Edge Extrude (EdgeExtruder), Fill Hole (FillHole, `fill_hole.fs`), Hole Plug (PlugGen), Fill Face (FaceFill), Rectangular Revolve (RectangularRevolve, `rectangular_revolve.fs`) |
| 5 - 3D Printing | Glue Grooves - Square, Glue Grooves - Round, folder 3D Print Adapter (imported library, unchanged) |
| 6 - Part Naming & Patterns | Engrave Part Number (AutoEngrave), Auto Name Parts (AutoNaming), Replicate Part (PartReplicateV2) |
| 7 - Old - Do Not Use | Gear (Old v1) (AutoGear), Gear Generator (Old) (GearGen), Replicate Part (Old v1) (PartReplicate), Rectangular Revolve (Old - Do Not Use) (DONOTUSErectangularrevolve) |

When adding a feature, put its tab in the matching folder and give it a plain name an FRC
student would search for.
