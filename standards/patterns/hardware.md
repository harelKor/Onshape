# Hardware we stock

Claude only suggests hardware listed here. Fill in what's actually on the shelf
(sizes, lengths, where to buy more). Stock materials and thicknesses stay in `materials.json`.

Rows marked *(Kepler)* were seen in the 2026 shooter CAD (1690-26-400). Being in the CAD doesn't
prove it's on the shelf — confirm and remove the mark.

## Fasteners
| Type | Sizes | Notes |
|---|---|---|
| Socket head cap screw | M5 × 6, 8, 10, 12, 16, 18, 20, 25, 30, 35, 55 *(Kepler)* | 16 and 20 mm most used |
| Button head screw | M5 × 10, 18, 20, 60; M4 × 10 *(Kepler)* | |
| Socket head cap screw | #10-32 × 1/4" *(Kepler)* | the only imperial bolts seen |
| Washers | M5 plain, normal and large *(Kepler)* | |
| Nyloc nuts | _?_ | Kepler mostly taps plates instead (see CN-9) |
| Rivets | _?_ | none seen in the shooter |

### Screws cut to length: Screw Library
Onshape Standard Content only has stock lengths. For screws we cut to length, insert from the
**Screw Library** document (CAD Resources folder,
<https://orbit1690.onshape.com/documents/8748c87b8ef17e45c2029b58>): Insert → Other documents →
Screw Library, then pick **Head** (socket / button / flat), **Size** (M2.5–M8, #8-32, #10-32,
1/4-20) and **Length** (any value). The part is steel, named like `M5 x 17 BHCS`, its description
says which stock length to cut it from, and its mate connector sits under the head (top of the
head for flat heads). Geometry comes from `featurescript/screw_body.fs`.

## Holes
| Hole | For | Notes |
|---|---|---|
| Ø5.2 | M5 clearance *(Kepler)* | |
| Ø4.2 | M5 tap drill *(Kepler)* | |
| Ø22.35 | 0.875" OD bearing *(Kepler)* | |
| Ø28.7 | 1.125" OD bearing *(Kepler)* | |
| Ø27.1 | 20×27×4 bearing *(Kepler)* | |

## Bearings
| Type | Bore | OD | Notes |
|---|---|---|---|
| Flanged, shielded | 3/8" rounded hex (10.25 mm) | 0.875" | *(Kepler)* |
| Flanged, shielded | 1/2" hex | 1.125" | *(Kepler)* |
| Radial | 20 mm | 27 mm, 4 mm wide | *(Kepler)* |

## Spacers, standoffs, collars
| Type | Sizes | Notes |
|---|---|---|
| Standoffs | _?_ | |
| Shaft collars | _?_ | |
| Retaining rings | _?_ | |

## Belts, chain, pulleys, gears
| Type | Sizes | Notes |
|---|---|---|
| Belts | 5M 9 mm wide (110T), 3M 9 mm wide (85T) *(Kepler)* | |
| Gears | 20 DP aluminum spur, 3/8" hex bore (14T) *(Kepler)* | |
| Chain | _?_ | |
