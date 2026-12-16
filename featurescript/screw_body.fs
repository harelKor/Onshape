FeatureScript 3132;
// Header/std version are matched to the target Feature Studio when pasted (or pushed).
import(path : "onshape/std/common.fs", version : "3132.0");

/**
 * Screw Body: draws one screw for the Screw Library document's configured part studio.
 *
 * Students don't use this feature directly. They insert the library part studio into an
 * assembly and pick Head, Size and Length from its configuration, which drives this feature.
 *
 * The screw sits at the origin: the face under the head (top of the head for flat heads) is
 * on the Top plane, the shank points down -Z. A mate connector there (Z up, out of the hole)
 * snaps onto hole mate connectors. Lengths follow the usual convention: under the head for
 * socket and button heads, overall for flat heads. The part is steel, named like
 * "M5 x 17 SHCS", and its description says which stock length to cut it from.
 */

export enum ScrewSize
{
    annotation { "Name" : "M2.5" }
    M2_5,
    annotation { "Name" : "M3" }
    M3,
    annotation { "Name" : "M4" }
    M4,
    annotation { "Name" : "M5" }
    M5,
    annotation { "Name" : "M6" }
    M6,
    annotation { "Name" : "M8" }
    M8,
    annotation { "Name" : "#8-32" }
    N8_32,
    annotation { "Name" : "#10-32" }
    N10_32,
    annotation { "Name" : "1/4-20" }
    Q1_4_20
}

export enum ScrewHead
{
    annotation { "Name" : "Socket head (SHCS)" }
    SOCKET,
    annotation { "Name" : "Button head (BHCS)" }
    BUTTON,
    annotation { "Name" : "Flat head (FHCS)" }
    FLAT
}

const SCREW_LENGTH_BOUNDS = { (meter) : [0.001, 0.016, 0.5], (millimeter) : 16, (inch) : 0.625 } as LengthBoundSpec;

/** Dimensions in mm (ISO 4762 / 7380 / 10642 and ASME B18.3). dk head diameter, k head height,
 *  s hex key, t socket depth, angle countersink angle in degrees. */
const SIZES = {
        ScrewSize.M2_5 : { "label" : "M2.5", "metric" : true, "d" : 2.5,
                    "socket" : { "dk" : 4.5, "k" : 2.5, "s" : 2, "t" : 1.1 },
                    "button" : { "dk" : 4.7, "k" : 1.4, "s" : 1.5, "t" : 0.8 },
                    "flat" : { "dk" : 5.5, "angle" : 90, "s" : 1.5, "t" : 0.85 } },
        ScrewSize.M3 : { "label" : "M3", "metric" : true, "d" : 3,
                    "socket" : { "dk" : 5.5, "k" : 3, "s" : 2.5, "t" : 1.3 },
                    "button" : { "dk" : 5.7, "k" : 1.65, "s" : 2, "t" : 1.04 },
                    "flat" : { "dk" : 6.72, "angle" : 90, "s" : 2, "t" : 1.1 } },
        ScrewSize.M4 : { "label" : "M4", "metric" : true, "d" : 4,
                    "socket" : { "dk" : 7, "k" : 4, "s" : 3, "t" : 2 },
                    "button" : { "dk" : 7.6, "k" : 2.2, "s" : 2.5, "t" : 1.3 },
                    "flat" : { "dk" : 8.96, "angle" : 90, "s" : 2.5, "t" : 1.5 } },
        ScrewSize.M5 : { "label" : "M5", "metric" : true, "d" : 5,
                    "socket" : { "dk" : 8.5, "k" : 5, "s" : 4, "t" : 2.5 },
                    "button" : { "dk" : 9.5, "k" : 2.75, "s" : 3, "t" : 1.56 },
                    "flat" : { "dk" : 11.2, "angle" : 90, "s" : 3, "t" : 1.9 } },
        ScrewSize.M6 : { "label" : "M6", "metric" : true, "d" : 6,
                    "socket" : { "dk" : 10, "k" : 6, "s" : 5, "t" : 3 },
                    "button" : { "dk" : 10.5, "k" : 3.3, "s" : 4, "t" : 2.08 },
                    "flat" : { "dk" : 13.44, "angle" : 90, "s" : 4, "t" : 2.2 } },
        ScrewSize.M8 : { "label" : "M8", "metric" : true, "d" : 8,
                    "socket" : { "dk" : 13, "k" : 8, "s" : 6, "t" : 4 },
                    "button" : { "dk" : 14, "k" : 4.4, "s" : 5, "t" : 2.6 },
                    "flat" : { "dk" : 17.92, "angle" : 90, "s" : 5, "t" : 3 } },
        ScrewSize.N8_32 : { "label" : "#8-32", "metric" : false, "d" : 4.166,
                    "socket" : { "dk" : 6.86, "k" : 4.17, "s" : 3.57, "t" : 2 },
                    "button" : { "dk" : 7.92, "k" : 2.18, "s" : 2.38, "t" : 1.2 },
                    "flat" : { "dk" : 8.43, "angle" : 82, "s" : 2.38, "t" : 1.3 } },
        ScrewSize.N10_32 : { "label" : "#10-32", "metric" : false, "d" : 4.826,
                    "socket" : { "dk" : 7.92, "k" : 4.83, "s" : 3.97, "t" : 2.4 },
                    "button" : { "dk" : 9.53, "k" : 2.67, "s" : 3.18, "t" : 1.5 },
                    "flat" : { "dk" : 9.78, "angle" : 82, "s" : 3.18, "t" : 1.6 } },
        ScrewSize.Q1_4_20 : { "label" : "1/4-20", "metric" : false, "d" : 6.35,
                    "socket" : { "dk" : 9.53, "k" : 6.35, "s" : 4.76, "t" : 3 },
                    "button" : { "dk" : 11.1, "k" : 3.35, "s" : 3.97, "t" : 1.9 },
                    "flat" : { "dk" : 12.88, "angle" : 82, "s" : 3.97, "t" : 2.2 } }
    };

/** Lengths sold off the shelf, used for the "cut from" note. Metric in mm, imperial in inches. */
const METRIC_STOCK_LENGTHS = [3, 4, 5, 6, 8, 10, 12, 16, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 90, 100, 110, 120];
const IMPERIAL_STOCK_LENGTHS = [0.25, 0.375, 0.5, 0.625, 0.75, 0.875, 1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 2.75, 3, 3.5, 4];

const STEEL = material("Steel", 7850 * kilogram / meter ^ 3);
const BUTTON_EDGE_FRACTION = 0.2;       // straight rim of a button head, as part of its height
const MIN_SHANK = 0.5 * millimeter;     // shortest screw below the head that still makes sense

annotation { "Feature Type Name" : "Screw Body",
             "Feature Type Description" : "One screw at the origin, driven by the Screw Library's configuration (head, size, length)." }
export const screwBody = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Head", "Default" : ScrewHead.SOCKET }
        definition.head is ScrewHead;

        annotation { "Name" : "Size", "Default" : ScrewSize.M5 }
        definition.size is ScrewSize;

        annotation { "Name" : "Length", "Description" : "Under the head; overall for flat heads" }
        isLength(definition.length, SCREW_LENGTH_BOUNDS);

        annotation { "Name" : "Hex socket", "Default" : true }
        definition.socket is boolean;
    }
    {
        const spec = screwSpec(definition.size, definition.head);
        if (definition.length < spec.sink + MIN_SHANK)
            throw regenError("Too short for this head: at least " ~ lengthText(spec.sink + MIN_SHANK, spec.metric), ["length"]);

        const origin = vector(0, 0, 0) * meter;
        const axis = { "origin" : origin, "direction" : vector(0, 0, -1) };
        makeScrew(context, id, spec, axis, definition.length, definition.socket);

        opMateConnector(context, id + "mate", {
                    "coordSystem" : coordSystem(origin, vector(1, 0, 0), vector(0, 0, 1)),
                    "owner" : qCreatedBy(id + "revolve", EntityType.BODY)
                });
    }, { "socket" : true });

/** Size and head dimensions as lengths. sink is how far the head goes below the face (flat heads). */
function screwSpec(screwSize is ScrewSize, head is ScrewHead) returns map
{
    const row = SIZES[screwSize];
    const headRow = head == ScrewHead.SOCKET ? row.socket : (head == ScrewHead.BUTTON ? row.button : row.flat);
    const d = row.d * millimeter;
    const dk = headRow.dk * millimeter;
    var spec = { "label" : row.label, "metric" : row.metric, "head" : head,
                 "d" : d, "dk" : dk, "s" : headRow.s * millimeter, "t" : headRow.t * millimeter,
                 "k" : 0 * millimeter, "sink" : 0 * millimeter };
    if (head == ScrewHead.FLAT)
        spec.sink = (dk - d) / 2 / tan(headRow.angle * degree / 2);
    else
        spec.k = headRow.k * millimeter;
    return spec;
}

/** Revolve the screw profile around the hole axis, cut the hex socket, then name it and make it steel. */
function makeScrew(context is Context, id is Id, spec is map, axis is map, len is ValueWithUnits, socket is boolean)
{
    const up = -axis.direction;
    const radial = perpendicularVector(axis.direction);
    const zero = 0 * millimeter;
    const r = spec.d / 2;
    const rk = spec.dk / 2;

    // Profile in a plane through the axis: x = radial, y = up out of the hole, origin at the hole centre.
    const sketch = newSketchOnPlane(context, id + "profile", { "sketchPlane" : plane(axis.origin, cross(radial, up), radial) });
    var points = [vector(zero, -len), vector(r, -len)];
    if (spec.head == ScrewHead.FLAT)
        points = concatenateArrays([points, [vector(r, -spec.sink), vector(rk, zero), vector(zero, zero)]]);
    else if (spec.head == ScrewHead.SOCKET)
        points = concatenateArrays([points, [vector(r, zero), vector(rk, zero), vector(rk, spec.k), vector(zero, spec.k)]]);
    else
        points = concatenateArrays([points, [vector(r, zero), vector(rk, zero), vector(rk, spec.k * BUTTON_EDGE_FRACTION)]]);
    for (var i = 0; i + 1 < size(points); i += 1)
        skLineSegment(sketch, "line" ~ i, { "start" : points[i], "end" : points[i + 1] });
    var last = points[size(points) - 1];
    if (spec.head == ScrewHead.BUTTON)
    {
        // Dome: circle centred on the axis through the rim top and the head top.
        const e = spec.k * BUTTON_EDGE_FRACTION;
        const centre = (spec.k ^ 2 - e ^ 2 - rk ^ 2) / (2 * (spec.k - e));
        const domeRadius = spec.k - centre;
        const midX = rk / 2;
        skArc(sketch, "dome", {
                    "start" : last,
                    "mid" : vector(midX, centre + sqrt(domeRadius ^ 2 - midX ^ 2)),
                    "end" : vector(zero, spec.k)
                });
        last = vector(zero, spec.k);
    }
    skLineSegment(sketch, "axis", { "start" : last, "end" : points[0] });
    skSolve(sketch);

    opRevolve(context, id + "revolve", {
                "entities" : qSketchRegion(id + "profile"),
                "axis" : line(axis.origin, axis.direction),
                "angleForward" : 360 * degree
            });
    opDeleteBodies(context, id + "deleteProfile", { "entities" : qCreatedBy(id + "profile", EntityType.BODY) });
    const body = qCreatedBy(id + "revolve", EntityType.BODY);

    if (socket)
    {
        const top = axis.origin + up * spec.k;
        const socketSketch = newSketchOnPlane(context, id + "socketSketch", { "sketchPlane" : plane(top, up, radial) });
        skRegularPolygon(socketSketch, "hex", {
                    "center" : vector(zero, zero),
                    "firstVertex" : vector(spec.s / 2 / cos(30 * degree), zero),
                    "sides" : 6
                });
        skSolve(socketSketch);
        opExtrude(context, id + "socketTool", {
                    "entities" : qSketchRegion(id + "socketSketch"),
                    "direction" : axis.direction,
                    "endBound" : BoundingType.BLIND,
                    "endDepth" : spec.t
                });
        opDeleteBodies(context, id + "deleteSocketSketch", { "entities" : qCreatedBy(id + "socketSketch", EntityType.BODY) });
        opBoolean(context, id + "socketCut", {
                    "tools" : qCreatedBy(id + "socketTool", EntityType.BODY),
                    "targets" : body,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
    }

    const headName = spec.head == ScrewHead.SOCKET ? "SHCS" : (spec.head == ScrewHead.BUTTON ? "BHCS" : "FHCS");
    setProperty(context, { "entities" : body, "propertyType" : PropertyType.NAME,
                "value" : spec.label ~ " x " ~ lengthText(len, spec.metric) ~ " " ~ headName });
    setProperty(context, { "entities" : body, "propertyType" : PropertyType.DESCRIPTION, "value" : stockNote(len, spec) });
    setProperty(context, { "entities" : body, "propertyType" : PropertyType.MATERIAL, "value" : STEEL });
}

/** "Cut from M5 x 20" when the length isn't sold, "Stock length" when it is. */
function stockNote(len is ValueWithUnits, spec is map) returns string
{
    const unit = spec.metric ? millimeter : inch;
    const stock = spec.metric ? METRIC_STOCK_LENGTHS : IMPERIAL_STOCK_LENGTHS;
    const value = len / unit;
    const tolerance = 0.01 * millimeter / unit;
    for (var stockLength in stock)
    {
        if (abs(stockLength - value) < tolerance)
            return "Stock length";
        if (stockLength > value)
            return "Cut from " ~ spec.label ~ " x " ~ lengthText(stockLength * unit, spec.metric);
    }
    return "Longer than stock lengths";
}

function lengthText(len is ValueWithUnits, metric is boolean) returns string
{
    if (metric)
        return toString(roundToPrecision(len / millimeter, 1));
    return toString(roundToPrecision(len / inch, 3)) ~ "\"";
}
