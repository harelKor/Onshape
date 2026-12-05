FeatureScript 3132;
// Header/std version are rewritten by push_feature_studio to match the target Feature Studio.
import(path : "onshape/std/common.fs", version : "3132.0");

/**
 * Capstan Drum: turns cylinders that stand for a capstan's pitch diameter (PD) into capstan
 * drums. Companion to Capstan Rope.
 *
 * For each selected PD cylinder face, on the part that owns it (or on the row's Part to cut, so a
 * reference cylinder can drive the cut of a different part):
 *  1. Rim: material is added from the PD out to PD + 2 x Rim height over the groove length
 *     (Rim height 0 adds nothing, so the groove is only cut into the existing part).
 *  2. Flanges (optional): a lip at each end of the rim so the rope can't walk off.
 *  3. Groove: a spiral of rope diameter + clearance, centred on the PD, cut Groove loops turns long
 *     and centred on the middle of the face (plus Axial offset), the same rule Capstan Rope uses.
 *  4. Anchor hole (optional): one radial hole in the groove at its middle, down to the axis, for
 *     tying off the rope.
 *
 * Align to rope: select the Capstan Rope body (or its path curve in Path only mode). The feature
 * probes where the rope crosses three lines along the drum, 120 degrees apart, and from those heights
 * takes the rope's spiral direction and phase. The groove is then shifted (by at most half a pitch)
 * so the rope sits exactly in it.
 */

const ROPE_DIAMETER_BOUNDS = { (meter) : [0.0001, 0.003, 0.05], (millimeter) : 3, (inch) : 0.125 } as LengthBoundSpec;
const WRAP_GAP_BOUNDS = { (meter) : [0, 0.0005, 0.05], (millimeter) : 0.5, (inch) : 0.02 } as LengthBoundSpec;
const CLEARANCE_BOUNDS = { (meter) : [0, 0.0003, 0.01], (millimeter) : 0.3, (inch) : 0.012 } as LengthBoundSpec;
const RIM_BOUNDS = { (meter) : [0, 0.0015, 0.05], (millimeter) : 1.5, (inch) : 0.06 } as LengthBoundSpec;
const FLANGE_HEIGHT_BOUNDS = { (meter) : [0.0001, 0.003, 0.05], (millimeter) : 3, (inch) : 0.125 } as LengthBoundSpec;
const FLANGE_WIDTH_BOUNDS = { (meter) : [0.0001, 0.002, 0.05], (millimeter) : 2, (inch) : 0.08 } as LengthBoundSpec;
const HOLE_DIAMETER_BOUNDS = { (meter) : [0.0001, 0.0035, 0.05], (millimeter) : 3.5, (inch) : 0.14 } as LengthBoundSpec;
const ROTATION_BOUNDS = { (degree) : [-360, 0, 360] } as AngleBoundSpec;
const GROOVE_LOOPS_BOUNDS = { (unitless) : [0.25, 4, 200] } as RealBoundSpec;

// Sampling and tolerances (not user inputs).
const SAMPLES_PER_TURN = 36;      // spline points per groove turn
const PROBE_COUNT = 3;            // rope probe lines, evenly spaced around the drum
const PROBE_EXTRA_PITCHES = 2;    // probe lines reach this many pitches past the groove
const PROBE_TOLERANCE_RATIO = 0.1; // rope counts as touching a probe within this x rope diameter
const PHASE_AGREEMENT = 0.9;      // how well probe heights must agree on one spiral (0..1)
const HOLE_START_CLEARANCE = 0.001; // metres: anchor hole sketch starts this far outside the rim/flange
const LENGTH_SLACK = 1e-6;          // metres: "drum longer than face" warning tolerance

annotation { "Feature Type Name" : "Capstan Drum",
             "Feature Type Description" : "Turns PD cylinders into capstan drums: rim, spiral rope groove, end flanges and an anchor hole. Can align the groove to a Capstan Rope." }
export const capstanDrum = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Drums", "Item name" : "Drum", "Driven query" : "face",
                     "Description" : "Select the cylinder face that stands for each drum's pitch diameter" }
        definition.drums is array;
        for (var item in definition.drums)
        {
            annotation { "Name" : "PD cylinder", "MaxNumberOfPicks" : 1,
                         "Filter" : EntityType.FACE && GeometryType.CYLINDER && ConstructionObject.NO && SketchObject.NO }
            item.face is Query;

            annotation { "Name" : "Part to cut (optional)", "MaxNumberOfPicks" : 1,
                         "Filter" : EntityType.BODY && BodyType.SOLID,
                         "Description" : "Rim, groove and hole go into this part instead of the PD cylinder's own body. The PD cylinder can then be a reference (e.g. a surface)." }
            item.targetPart is Query;

            annotation { "Name" : "Groove loops", "Description" : "Make it at least the loops the rope uses + 1" }
            isReal(item.loops, GROOVE_LOOPS_BOUNDS);

            annotation { "Name" : "Flip spiral direction", "Description" : "Ignored when aligned to a rope" }
            item.flipSpiral is boolean;

            annotation { "Name" : "Axial offset", "Description" : "Slides the groove along the drum (0 = centred on the middle of the face)" }
            isLength(item.offset, ZERO_DEFAULT_LENGTH_BOUNDS);

            annotation { "Name" : "Rotate groove ends", "Description" : "Turns the groove's start and end (and the anchor hole) around the drum. The groove slides along its own spiral, so it stays aligned to the rope." }
            isAngle(item.rotation, ROTATION_BOUNDS);
        }

        annotation { "Name" : "Rope diameter", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.ropeDiameter, ROPE_DIAMETER_BOUNDS);

        annotation { "Name" : "Gap between loops", "Description" : "Groove pitch = rope diameter + this gap (match Capstan Rope)",
                     "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.wrapGap, WRAP_GAP_BOUNDS);

        annotation { "Name" : "Groove clearance", "Description" : "Groove diameter = rope diameter + this",
                     "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.clearance, CLEARANCE_BOUNDS);

        annotation { "Name" : "Rim height", "Description" : "Drum outer diameter = PD + 2 x this. 0 = add nothing, only cut the groove into the part",
                     "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.rimHeight, RIM_BOUNDS);

        annotation { "Name" : "End flanges" }
        definition.flanges is boolean;
        if (definition.flanges)
        {
            annotation { "Name" : "Flange height", "Description" : "Above the drum outer diameter", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
            isLength(definition.flangeHeight, FLANGE_HEIGHT_BOUNDS);

            annotation { "Name" : "Flange width", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
            isLength(definition.flangeWidth, FLANGE_WIDTH_BOUNDS);
        }

        annotation { "Name" : "Rope anchor hole", "Description" : "One radial hole in the groove at its middle, down to the axis" }
        definition.anchorHoles is boolean;
        if (definition.anchorHoles)
        {
            annotation { "Name" : "Anchor hole diameter", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
            isLength(definition.holeDiameter, HOLE_DIAMETER_BOUNDS);
        }

        annotation { "Name" : "Align to rope", "Description" : "Optional: the Capstan Rope body, or its path curve",
                     "Filter" : (EntityType.BODY && BodyType.SOLID) || EntityType.EDGE }
        definition.rope is Query;
    }
    {
        if (size(definition.drums) == 0)
            throw regenError("Select at least one PD cylinder.", ["drums"]);

        const ropeDiameter = definition.ropeDiameter / meter;
        const pitch = ropeDiameter + definition.wrapGap / meter;
        const grooveRadius = (ropeDiameter + definition.clearance / meter) / 2;
        if (2 * grooveRadius >= pitch)
            throw regenError("Groove (rope + clearance) is as wide as the pitch, so loops would cut into each other. Lower Groove clearance or raise Gap between loops.", ["clearance", "wrapGap"]);

        // Read every drum before changing any geometry, so later faces are not affected by earlier cuts.
        var drums = [];
        for (var i = 0; i < size(definition.drums); i += 1)
        {
            const item = definition.drums[i];
            const hasTarget = item.targetPart != undefined && !isQueryEmpty(context, item.targetPart);
            const roller = evDrumFace(context, item.face, hasTarget);
            if (roller.radius <= grooveRadius)
                throw regenError("PD is too small for this rope.", ["drums", "ropeDiameter"]);
            drums = append(drums, {
                        "roller" : roller,
                        "part" : qUnion(evaluateQuery(context, hasTarget ? item.targetPart : qOwnerBody(item.face))),
                        "loops" : item.loops,
                        "hand" : item.flipSpiral ? -1 : 1,
                        "centre" : roller.axialMid + item.offset / meter,
                        "startTurn" : item.rotation == undefined ? 0 : item.rotation / (360 * degree)
                    });
        }

        const hasRope = !isQueryEmpty(context, definition.rope);
        const ropeIsPath = hasRope && !isQueryEmpty(context, qEntityFilter(definition.rope, EntityType.EDGE));

        var report = [];
        for (var i = 0; i < size(drums); i += 1)
        {
            var drum = drums[i];
            const drumId = id + ("drum" ~ i);
            var note = "Drum " ~ (i + 1) ~ ": OD " ~ roundToPrecision(2 * (drum.roller.radius + definition.rimHeight / meter) * 1000, 2) ~ " mm";

            if (hasRope)
            {
                const probeRadius = drum.roller.radius + (ropeIsPath ? 0 : ropeDiameter / 2);
                const halfSpan = pitch * (drum.loops / 2 + PROBE_EXTRA_PITCHES);
                const crossings = ropeCrossings(context, drumId + "probe", definition.rope, drum.roller, probeRadius,
                    drum.centre - halfSpan, drum.centre + halfSpan, ropeDiameter * PROBE_TOLERANCE_RATIO);
                const fit = ropeSpiral(crossings, pitch, drum.hand);
                if (fit.found)
                {
                    drum.hand = fit.hand;
                    // Unaligned groove crosses angle 0 at z = centre - hand * pitch * loops / 2 (mod pitch).
                    var shift = positiveMod(fit.phase - (drum.centre - drum.hand * pitch * drum.loops / 2), pitch);
                    if (shift > pitch / 2)
                        shift -= pitch;
                    drum.centre += shift;
                    note = note ~ ", groove shifted " ~ roundToPrecision(shift * 1000, 2) ~ " mm to match the rope";
                }
                else
                {
                    reportFeatureWarning(context, id, "Drum " ~ (i + 1) ~ ": " ~ fit.reason ~ " Groove left centred.");
                }
            }

            // Rotating the ends slides the groove along its own spiral: start angle and centre move together.
            drum.centre += drum.hand * pitch * drum.startTurn;
            buildDrum(context, drumId, definition, drum, pitch, grooveRadius);
            report = append(report, note);
        }

        var info = "";
        for (var i = 0; i < size(report); i += 1)
            info = info ~ (i > 0 ? ". " : "") ~ report[i];
        reportFeatureInfo(context, id, info ~ ".");
    }, { "flanges" : false, "anchorHoles" : false, "flangeHeight" : 3 * millimeter, "flangeWidth" : 2 * millimeter,
         "holeDiameter" : 3.5 * millimeter, "rope" : qNothing() });

// ---------------------------------------------------------------------------------------------
// Drum geometry (unitless metres; z = position along the drum axis from its origin)
// ---------------------------------------------------------------------------------------------

/** Axis, origin, x direction, PD radius and the axial middle and ends of the selected face. */
function evDrumFace(context is Context, face is Query, hasTarget is boolean) returns map
{
    if (isQueryEmpty(context, face))
        throw regenError("Select a PD cylinder face.", ["drums"]);
    const surface = evSurfaceDefinition(context, { "face" : face });
    if (!(surface is Cylinder))
        throw regenError("Select a cylindrical face.", ["drums"]);
    if (!hasTarget && isQueryEmpty(context, qBodyType(qOwnerBody(face), BodyType.SOLID)))
        throw regenError("The PD cylinder is not on a solid part: pick a Part to cut for this drum.", ["drums"]);
    const cSys = surface.coordSystem;
    const faceBounds = evBox3d(context, { "topology" : face, "cSys" : cSys, "tight" : true });
    const axis = normalize(cSys.zAxis);
    const x = normalize(cSys.xAxis);
    return {
            "origin" : cSys.origin / meter,
            "axis" : axis,
            "x" : x,
            "y" : cross(axis, x),
            "radius" : surface.radius / meter,
            "faceStart" : faceBounds.minCorner[2] / meter,
            "faceEnd" : faceBounds.maxCorner[2] / meter,
            "axialMid" : (faceBounds.minCorner[2] + faceBounds.maxCorner[2]) / 2 / meter
        };
}

function radialAt(roller is map, angle is ValueWithUnits) returns Vector
{
    return roller.x * cos(angle) + roller.y * sin(angle);
}

function pointAt(roller is map, radial is Vector, radius is number, z is number) returns Vector
{
    return roller.origin + radial * radius + roller.axis * z;
}

function positiveMod(value is number, period is number) returns number
{
    return value - floor(value / period) * period;
}

/** Rim, flanges, groove and anchor hole for one drum, on its target part. */
function buildDrum(context is Context, id is Id, definition is map, drum is map, pitch is number, grooveRadius is number)
{
    const roller = drum.roller;
    const rim = definition.rimHeight / meter;
    const rimStart = drum.centre - pitch * (drum.loops + 1) / 2;
    const rimEnd = drum.centre + pitch * (drum.loops + 1) / 2;

    // 1-2. Rim and flanges, added to the part (nothing added when rim is 0 and there are no flanges).
    var added = [];
    if (rim > 0)
        added = append(added, drumRing(context, id + "rim", roller, roller.radius, roller.radius + rim, rimStart, rimEnd));
    var outerStart = rimStart;
    var outerEnd = rimEnd;
    var outerRadius = roller.radius + rim;
    if (definition.flanges)
    {
        const width = definition.flangeWidth / meter;
        const flangeRadius = roller.radius + rim + definition.flangeHeight / meter;
        added = append(added, drumRing(context, id + "flangeStart", roller, roller.radius, flangeRadius, rimStart - width, rimStart));
        added = append(added, drumRing(context, id + "flangeEnd", roller, roller.radius, flangeRadius, rimEnd, rimEnd + width));
        outerStart = rimStart - width;
        outerEnd = rimEnd + width;
        outerRadius = flangeRadius;
    }
    if (outerStart < roller.faceStart - LENGTH_SLACK || outerEnd > roller.faceEnd + LENGTH_SLACK)
        reportFeatureWarning(context, id, "The drum is longer than the selected face; it hangs past the face's ends.");
    if (size(added) > 0)
    {
        opBoolean(context, id + "add", {
                    "tools" : qUnion(added), "targets" : drum.part,
                    "operationType" : BooleanOperationType.UNION, "targetsAndToolsNeedGrouping" : true
                });
    }

    // 3. Groove: a spiral starting at angle startTurn (in turns), loops turns long, centred on drum.centre.
    const grooveStart = drum.centre - drum.hand * pitch * drum.loops / 2;
    const segments = ceil(drum.loops * SAMPLES_PER_TURN);
    var points = [];
    for (var i = 0; i <= segments; i += 1)
    {
        const s = drum.loops * i / segments;
        points = append(points, pointAt(roller, radialAt(roller, 2 * PI * (s + drum.startTurn) * radian), roller.radius, grooveStart + drum.hand * pitch * s) * meter);
    }
    opFitSpline(context, id + "groovePath", { "points" : points });
    const path = qCreatedBy(id + "groovePath", EntityType.EDGE);
    const start = evEdgeTangentLine(context, { "edge" : path, "parameter" : 0 });
    const profile = newSketchOnPlane(context, id + "grooveProfile", { "sketchPlane" : plane(start.origin, start.direction) });
    skCircle(profile, "groove", { "center" : vector(0, 0) * meter, "radius" : grooveRadius * meter });
    skSolve(profile);
    try silent
    {
        opSweep(context, id + "groove", { "profiles" : qSketchRegion(id + "grooveProfile"), "path" : path });
    }
    if (isQueryEmpty(context, qCreatedBy(id + "groove", EntityType.BODY)))
        throw regenError("Could not make the groove. Try a larger Gap between loops or smaller Groove clearance.", ["clearance"]);
    var removed = [qCreatedBy(id + "groove", EntityType.BODY)];

    // 4. One anchor hole in the groove at its middle turn (z = drum.centre).
    if (definition.anchorHoles)
    {
        const radial = radialAt(roller, 2 * PI * (drum.loops / 2 + drum.startTurn) * radian);
        removed = append(removed, radialHole(context, id + "hole", roller, radial, drum.centre,
                    outerRadius + HOLE_START_CLEARANCE, definition.holeDiameter));
    }

    opBoolean(context, id + "cut", {
                "tools" : qUnion(removed), "targets" : drum.part,
                "operationType" : BooleanOperationType.SUBTRACTION
            });
    opDeleteBodies(context, id + "cleanup", {
                "entities" : qUnion([qCreatedBy(id + "groovePath", EntityType.BODY), qCreatedBy(id + "grooveProfile", EntityType.BODY)])
            });
}


/** Solid ring between two radii from z = zStart to zEnd around the drum axis. Returns its body. */
function drumRing(context is Context, id is Id, roller is map, innerRadius is number, outerRadius is number,
        zStart is number, zEnd is number) returns Query
{
    const sketchPlane = plane(pointAt(roller, roller.x, 0, zStart) * meter, roller.axis, roller.x);
    const sketch = newSketchOnPlane(context, id + "sketch", { "sketchPlane" : sketchPlane });
    skCircle(sketch, "outer", { "center" : vector(0, 0) * meter, "radius" : outerRadius * meter });
    skCircle(sketch, "inner", { "center" : vector(0, 0) * meter, "radius" : innerRadius * meter });
    skSolve(sketch);
    opExtrude(context, id + "extrude", {
                "entities" : qSketchRegion(id + "sketch", true),
                "direction" : roller.axis,
                "endBound" : BoundingType.BLIND,
                "endDepth" : (zEnd - zStart) * meter
            });
    opDeleteBodies(context, id + "deleteSketch", { "entities" : qCreatedBy(id + "sketch", EntityType.BODY) });
    return qCreatedBy(id + "extrude", EntityType.BODY);
}

/** Cylinder from `fromRadius` straight in to the drum axis, at angle `radial` and height z. Returns its body. */
function radialHole(context is Context, id is Id, roller is map, radial is Vector, z is number, fromRadius is number,
        diameter is ValueWithUnits) returns Query
{
    const sketchPlane = plane(pointAt(roller, radial, fromRadius, z) * meter, radial, roller.axis);
    const sketch = newSketchOnPlane(context, id + "sketch", { "sketchPlane" : sketchPlane });
    skCircle(sketch, "hole", { "center" : vector(0, 0) * meter, "radius" : diameter / 2 });
    skSolve(sketch);
    opExtrude(context, id + "extrude", {
                "entities" : qSketchRegion(id + "sketch"),
                "direction" : -radial,
                "endBound" : BoundingType.BLIND,
                "endDepth" : fromRadius * meter
            });
    opDeleteBodies(context, id + "deleteSketch", { "entities" : qCreatedBy(id + "sketch", EntityType.BODY) });
    return qCreatedBy(id + "extrude", EntityType.BODY);
}

// ---------------------------------------------------------------------------------------------
// Aligning to the rope
// ---------------------------------------------------------------------------------------------

/**
 * Heights where the rope touches PROBE_COUNT lines parallel to the drum axis, evenly spaced around
 * it at `radius` (the rope's crest for a body, its centre for a path curve). Probes the rope misses
 * are left out.
 */
function ropeCrossings(context is Context, id is Id, rope is Query, roller is map, radius is number,
        zStart is number, zEnd is number, tolerance is number) returns array
{
    var crossings = [];
    for (var k = 0; k < PROBE_COUNT; k += 1)
    {
        const radial = radialAt(roller, 2 * PI * k / PROBE_COUNT * radian);
        const probeId = id + ("line" ~ k);
        opFitSpline(context, probeId, { "points" : [pointAt(roller, radial, radius, zStart) * meter, pointAt(roller, radial, radius, zEnd) * meter] });
        const distance = evDistance(context, { "side0" : rope, "side1" : qCreatedBy(probeId, EntityType.EDGE) });
        if (distance.distance / meter < tolerance)
        {
            const onProbe = distance.sides[1].point / meter;
            crossings = append(crossings, { "index" : k, "z" : dot(onProbe - roller.origin, roller.axis) });
        }
    }
    opDeleteBodies(context, id + "delete", { "entities" : qCreatedBy(id, EntityType.BODY) });
    return crossings;
}

/**
 * Spiral direction and phase from probe heights. A spiral of direction h crosses probe k at
 * phase + h * pitch * k / PROBE_COUNT (mod pitch); the direction whose phases agree best wins and the
 * phase is their circular mean. With a single crossing the row's own direction is kept.
 */
function ropeSpiral(crossings is array, pitch is number, defaultHand is number) returns map
{
    if (size(crossings) == 0)
        return { "found" : false, "reason" : "the rope doesn't touch this drum." };
    var best = { "agreement" : -1 };
    const hands = size(crossings) == 1 ? [defaultHand] : [1, -1];
    for (var hand in hands)
    {
        var sumCos = 0;
        var sumSin = 0;
        for (var crossing in crossings)
        {
            const phase = positiveMod(crossing.z - hand * pitch * crossing.index / PROBE_COUNT, pitch);
            const angle = 2 * PI * phase / pitch * radian;
            sumCos += cos(angle);
            sumSin += sin(angle);
        }
        const agreement = sqrt(sumCos ^ 2 + sumSin ^ 2) / size(crossings);
        if (agreement > best.agreement)
        {
            best = {
                    "agreement" : agreement, "hand" : hand,
                    "phase" : positiveMod(atan2(sumSin, sumCos) / (2 * PI * radian) * pitch, pitch)
                };
        }
    }
    if (best.agreement < PHASE_AGREEMENT)
        return { "found" : false, "reason" : "the rope's spiral doesn't match this groove pitch (check Rope diameter and Gap between loops)." };
    return { "found" : true, "hand" : best.hand, "phase" : best.phase };
}
