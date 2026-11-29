FeatureScript 3132;
// Header/std version are rewritten by push_feature_studio to match the target Feature Studio.
import(path : "onshape/std/common.fs", version : "3132.0");

/**
 * Capstan Rope: builds the closed rope loop of a two-roller capstan without modelling the
 * drum spirals.
 *
 * Select two rollers (cylindrical faces or circular edges) that stand for the rope's pitch
 * diameter. The rope wraps a spiral on roller A, runs along line 1 to roller B, wraps a spiral
 * on roller B, and runs along line 2 back to the start of spiral A.
 *
 *  - Each spiral is centred on the middle of its selected cylinder face (the face's middle mate
 *    connector), or on the plane of a selected circle edge, plus an optional axial offset.
 *  - Optional idlers on either line: the rope runs on the idler's surface, bends around it on
 *    the inside of the turn (Flip wrap side to change) and keeps its trajectory: it meets the
 *    idler at whatever height the line reaches it and keeps the same slope around it.
 *  - Every straight piece is tangent to the two cylinders it joins, so axes can be at any angle:
 *    parallel rollers, or a horizontal and a vertical roller with diagonal lines.
 *  - Line contact points are fixed by the geometry, so the loops are rounded to the nearest
 *    count that joins both lines; the feature reports the loops it used.
 *
 * The centreline is one closed fitted spline (spirals sampled SAMPLES_PER_TURN times per turn),
 * so the joins between wraps and lines are smooth and the sweep is a single clean body.
 */

export enum CapstanDiameterType
{
    annotation { "Name" : "Pitch diameter (rope centre)" } PITCH,
    annotation { "Name" : "Drum surface (rope sits on it)" } SURFACE
}

const ROPE_DIAMETER_BOUNDS = { (meter) : [0.0001, 0.003, 0.05], (millimeter) : 3, (inch) : 0.125 } as LengthBoundSpec;
const WRAP_GAP_BOUNDS = { (meter) : [0, 0.0005, 0.05], (millimeter) : 0.5, (inch) : 0.02 } as LengthBoundSpec;
const LOOPS_BOUNDS = { (unitless) : [0, 3, 200] } as RealBoundSpec;

// Path sampling, solver limits and tolerances (not user inputs).
const SAMPLES_PER_TURN = 36;   // spline points per full turn of a wrap
const MIN_LINE_SEGMENTS = 2;   // so every line has a midpoint (the spline seam sits on line 1)
const MAX_LINE_SEGMENTS = 200; // spline points along each straight rope line
const TANGENT_ITERATIONS = 100;
const LAYOUT_ITERATIONS = 100;
const LENGTH_TOLERANCE = 1e-10; // metres
const TURNS_TOLERANCE = 1e-9;
const HEIGHT_TOLERANCE = 1e-8; // metres

annotation { "Feature Type Name" : "Capstan Rope",
             "Feature Type Description" : "Closed rope loop of a two-roller capstan: a spiral on each roller joined by two tangent lines, optionally around idlers. Rollers may be parallel or at an angle." }
export const capstanRope = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Roller A", "MaxNumberOfPicks" : 1,
                     "Filter" : (EntityType.FACE && GeometryType.CYLINDER) || (EntityType.EDGE && (GeometryType.CIRCLE || GeometryType.ARC)) }
        definition.rollerA is Query;

        annotation { "Name" : "Roller B", "MaxNumberOfPicks" : 1,
                     "Filter" : (EntityType.FACE && GeometryType.CYLINDER) || (EntityType.EDGE && (GeometryType.CIRCLE || GeometryType.ARC)) }
        definition.rollerB is Query;

        annotation { "Name" : "Selected diameter is", "Default" : CapstanDiameterType.PITCH }
        definition.diameterType is CapstanDiameterType;

        annotation { "Name" : "Rope diameter", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.ropeDiameter, ROPE_DIAMETER_BOUNDS);

        annotation { "Name" : "Gap between loops", "Description" : "Spiral pitch = rope diameter + this gap",
                     "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.wrapGap, WRAP_GAP_BOUNDS);

        annotation { "Name" : "Loops on roller A", "Description" : "Rounded to the nearest count that meets both rope lines" }
        isReal(definition.loopsA, LOOPS_BOUNDS);

        annotation { "Name" : "Loops on roller B", "Description" : "Rounded to the nearest count that meets both rope lines" }
        isReal(definition.loopsB, LOOPS_BOUNDS);

        annotation { "Name" : "Flip wrap side A", "Description" : "Rope goes around roller A the other way" }
        definition.flipSideA is boolean;

        annotation { "Name" : "Flip spiral direction A", "Description" : "Spiral on roller A advances the other way along the axis" }
        definition.flipSpiralA is boolean;

        annotation { "Name" : "Flip wrap side B", "Description" : "Rope goes around roller B the other way" }
        definition.flipSideB is boolean;

        annotation { "Name" : "Flip spiral direction B", "Description" : "Spiral on roller B advances the other way along the axis" }
        definition.flipSpiralB is boolean;

        annotation { "Name" : "Axial offset A", "Description" : "Slides spiral A along its roller (0 = centred on the middle of the face)" }
        isLength(definition.offsetA, ZERO_DEFAULT_LENGTH_BOUNDS);

        annotation { "Name" : "Axial offset B", "Description" : "Slides spiral B along its roller (0 = centred on the middle of the face)" }
        isLength(definition.offsetB, ZERO_DEFAULT_LENGTH_BOUNDS);

        annotation { "Name" : "Idlers on line 1 (A to B)", "Item name" : "Idler", "Driven query" : "idler",
                     "Description" : "In the order the rope meets them going from A to B. Drag rows to reorder." }
        definition.idlers1 is array;
        for (var item in definition.idlers1)
        {
            annotation { "Name" : "Idler", "MaxNumberOfPicks" : 1,
                         "Filter" : (EntityType.FACE && GeometryType.CYLINDER) || (EntityType.EDGE && (GeometryType.CIRCLE || GeometryType.ARC)) }
            item.idler is Query;

            annotation { "Name" : "Flip wrap side", "Description" : "Rope goes around this idler the other way" }
            item.flipSide is boolean;
        }

        annotation { "Name" : "Idlers on line 2 (B to A)", "Item name" : "Idler", "Driven query" : "idler2",
                     "Description" : "In the order the rope meets them going from B back to A. Drag rows to reorder." }
        definition.idlers2 is array;
        for (var item in definition.idlers2)
        {
            annotation { "Name" : "Idler", "MaxNumberOfPicks" : 1,
                         "Filter" : (EntityType.FACE && GeometryType.CYLINDER) || (EntityType.EDGE && (GeometryType.CIRCLE || GeometryType.ARC)) }
            item.idler2 is Query;

            annotation { "Name" : "Flip wrap side", "Description" : "Rope goes around this idler the other way" }
            item.flipSide2 is boolean;
        }

        annotation { "Name" : "Path only (no solid)", "Description" : "Make just the centreline curve; faster to rebuild" }
        definition.pathOnly is boolean;
    }
    {
        const ropeDiameter = definition.ropeDiameter / meter;
        const pitch = ropeDiameter + definition.wrapGap / meter;
        const rollerOffset = definition.diameterType == CapstanDiameterType.SURFACE ? ropeDiameter / 2 : 0;

        const rollerA = evRoller(context, definition.rollerA, "rollerA", rollerOffset);
        const rollerB = evRoller(context, definition.rollerB, "rollerB", rollerOffset);
        for (var roller in [[rollerA, "rollerA"], [rollerB, "rollerB"]])
        {
            if (roller[0].radius <= ropeDiameter / 2)
                throw regenError("Roller is too small for this rope: its pitch radius must be larger than the rope radius.", [roller[1], "ropeDiameter"]);
        }

        // The rope loop in order: spiral A, idlers on line 1, spiral B, idlers on line 2.
        const spiralA = spiralElement(rollerA, "rollerA", definition.offsetA, definition.flipSideA, definition.flipSpiralA, definition.loopsA, pitch);
        const spiralB = spiralElement(rollerB, "rollerB", definition.offsetB, definition.flipSideB, definition.flipSpiralB, definition.loopsB, pitch);
        const idlers1 = idlerElements(context, definition.idlers1, "idler", "flipSide", "idlers1", ropeDiameter / 2);
        const idlers2 = idlerElements(context, definition.idlers2, "idler2", "flipSide2", "idlers2", ropeDiameter / 2);
        const indexB = 1 + size(idlers1);
        const elements = chooseIdlerSides(concatenateArrays([[spiralA], idlers1, [spiralB], idlers2]));

        const layout = solveLayout(elements);
        const points = ropePoints(elements, layout);

        opFitSpline(context, id + "path", { "points" : points });
        const path = qCreatedBy(id + "path", EntityType.EDGE);
        const ropeLength = evLength(context, { "entities" : path });

        if (!definition.pathOnly)
        {
            const start = evEdgeTangentLine(context, { "edge" : path, "parameter" : 0 });
            const sketch = newSketchOnPlane(context, id + "profile", { "sketchPlane" : plane(start.origin, start.direction) });
            skCircle(sketch, "rope", { "center" : vector(0, 0) * meter, "radius" : definition.ropeDiameter / 2 });
            skSolve(sketch);
            try silent
            {
                opSweep(context, id + "sweep", { "profiles" : qSketchRegion(id + "profile"), "path" : path });
            }
            if (isQueryEmpty(context, qCreatedBy(id + "sweep", EntityType.BODY)))
            {
                throw regenError("Could not sweep the rope; loops or lines may be touching. Increase Gap between loops or flip a wrap side.", ["wrapGap"]);
            }
            opDeleteBodies(context, id + "cleanup", {
                        "entities" : qUnion([qCreatedBy(id + "profile", EntityType.BODY), qCreatedBy(id + "path", EntityType.BODY)])
                    });
        }

        reportFeatureInfo(context, id, "Rope length " ~ roundToPrecision(ropeLength / millimeter, 1) ~ " mm. Loops used: A " ~
                roundToPrecision(layout[0].turns, 2) ~ ", B " ~ roundToPrecision(layout[indexB].turns, 2) ~ ".");
    }, { "flipSideA" : false, "flipSpiralA" : false, "flipSideB" : false, "flipSpiralB" : false,
         "pathOnly" : false, "diameterType" : CapstanDiameterType.PITCH, "idlers1" : [], "idlers2" : [] });

// ---------------------------------------------------------------------------------------------
// Inputs -> loop elements (all unitless metres; z = position along a roller's axis from its origin)
// ---------------------------------------------------------------------------------------------

/** Axis, origin, rope-centre radius and the axial middle of the selected face (0 for an edge). */
function evRoller(context is Context, roller is Query, field is string, radiusOffset is number) returns map
{
    if (isQueryEmpty(context, roller))
        throw regenError("Select a cylindrical face or a circular edge.", [field]);

    var cSys;
    var radius;
    var axialMid = 0;
    if (!isQueryEmpty(context, qEntityFilter(roller, EntityType.FACE)))
    {
        const surface = evSurfaceDefinition(context, { "face" : roller });
        if (!(surface is Cylinder))
            throw regenError("Select a cylindrical face or a circular edge.", [field]);
        cSys = surface.coordSystem;
        radius = surface.radius;
        const faceBounds = evBox3d(context, { "topology" : roller, "cSys" : cSys, "tight" : true });
        axialMid = (faceBounds.minCorner[2] + faceBounds.maxCorner[2]) / 2 / meter;
    }
    else
    {
        const curve = evCurveDefinition(context, { "edge" : roller });
        if (!(curve is Circle))
            throw regenError("Select a cylindrical face or a circular edge.", [field]);
        cSys = curve.coordSystem;
        radius = curve.radius;
    }
    return {
            "origin" : cSys.origin / meter,
            "axis" : normalize(cSys.zAxis),
            "radius" : radius / meter + radiusOffset,
            "axialMid" : axialMid
        };
}

/**
 * A wrap on a roller or idler. sigma = way around the axis the rope travels (+1 counterclockwise),
 * lead = axial advance per turn (0 for an idler), centre = axial middle of the wrap.
 */
function spiralElement(roller is map, field is string, offset is ValueWithUnits, flipSide is boolean,
        flipSpiral is boolean, loops is number, pitch is number) returns map
{
    return {
            "roller" : roller, "field" : field, "isSpiral" : true,
            "centre" : roller.axialMid + offset / meter,
            "sigma" : flipSide ? -1 : 1,
            "lead" : (flipSpiral ? -1 : 1) * pitch,
            "loops" : loops
        };
}

/** Idlers: the rope runs on the selected surface (plus rope radius); heights come from solveLayout. */
function idlerElements(context is Context, items is array, queryKey is string, flipKey is string, field is string,
        ropeRadius is number) returns array
{
    var elements = [];
    for (var item in items)
    {
        const roller = evRoller(context, item[queryKey], field, ropeRadius);
        elements = append(elements, {
                    "roller" : roller, "field" : field, "isSpiral" : false,
                    "centre" : roller.axialMid, "lead" : 0, "flipSide" : item[flipKey]
                });
    }
    return elements;
}

/** Each idler bends the rope toward the inside of the turn its neighbours make, unless flipped. */
function chooseIdlerSides(elements is array) returns array
{
    const count = size(elements);
    var result = elements;
    for (var i = 0; i < count; i += 1)
    {
        if (elements[i].isSpiral)
            continue;
        const previous = elementCentre(elements[(i + count - 1) % count]);
        const here = elementCentre(elements[i]);
        const next = elementCentre(elements[(i + 1) % count]);
        const turn = dot(cross(here - previous, next - here), elements[i].roller.axis);
        const sigma = turn >= 0 ? 1 : -1;
        result[i].sigma = elements[i].flipSide ? -sigma : sigma;
    }
    return result;
}

function elementCentre(element is map) returns Vector
{
    return element.roller.origin + element.roller.axis * element.centre;
}

// ---------------------------------------------------------------------------------------------
// Tangent lines and layout
// ---------------------------------------------------------------------------------------------

function surfacePoint(roller is map, radial is Vector, z is number) returns Vector
{
    return roller.origin + radial * roller.radius + roller.axis * z;
}

/**
 * Radial direction of the point at height z where a line through `other` touches the roller
 * (2D tangent from a point to a circle). sign = -sigma when the rope leaves the roller toward
 * `other`, +sigma when it arrives from `other`, so the rope runs the chosen way around.
 */
function tangentRadial(roller is map, z is number, other is Vector, sign is number, field is string) returns Vector
{
    const relative = other - (roller.origin + roller.axis * z);
    const across = relative - roller.axis * dot(relative, roller.axis);
    const distance = norm(across);
    if (distance <= roller.radius)
        throw regenError("A rope line would pass through a roller or idler. Move it, change the loops or flip a wrap side.", [field]);
    const toward = across / distance;
    const ratio = roller.radius / distance;
    return toward * ratio + cross(roller.axis, toward) * (sign * sqrt(1 - ratio ^ 2));
}

/** Straight rope line leaving element `from` at height fromZ and arriving on `to` at height toZ. */
function ropeLine(from is map, fromZ is number, to is map, toZ is number) returns map
{
    var fromPoint = from.roller.origin + from.roller.axis * fromZ;
    var toPoint = to.roller.origin + to.roller.axis * toZ;
    var fromRadial;
    var toRadial;
    for (var i = 0; i < TANGENT_ITERATIONS; i += 1)
    {
        fromRadial = tangentRadial(from.roller, fromZ, toPoint, -from.sigma, from.field);
        const newFrom = surfacePoint(from.roller, fromRadial, fromZ);
        toRadial = tangentRadial(to.roller, toZ, newFrom, to.sigma, to.field);
        const newTo = surfacePoint(to.roller, toRadial, toZ);
        const moved = norm(newFrom - fromPoint) + norm(newTo - toPoint);
        fromPoint = newFrom;
        toPoint = newTo;
        if (moved < LENGTH_TOLERANCE)
            break;
    }
    return { "fromRadial" : fromRadial, "toRadial" : toRadial };
}

/** Turns (0..1) from radial `start` to radial `end`, going the element's way around. */
function turnFraction(axis is Vector, start is Vector, end is Vector, sigma is number) returns number
{
    const fraction = atan2(dot(cross(axis, start), end) * sigma, dot(start, end)) / (2 * PI * radian);
    return fraction < 0 ? fraction + 1 : fraction;
}

/** Nearest turn count to `requested` that ends `fraction` of a turn past the start. */
function matchTurns(requested is number, fraction is number) returns number
{
    return max(round(requested - fraction), 0) + fraction;
}

/**
 * Spirals are centred on their rollers, so the line contact heights depend on the loop counts and
 * the loop counts depend on where the lines touch. Idler heights follow the rope's trajectory.
 * Iterate until everything agrees. Returns, per element, where its wrap starts (radial, z), how
 * many turns it makes and how far it rises along its axis.
 */
function solveLayout(elements is array) returns array
{
    const count = size(elements);
    var turns = [];
    var idlerStart = []; // rope heights on each idler (unused for spirals)
    var idlerEnd = [];
    for (var element in elements)
    {
        turns = append(turns, element.isSpiral ? element.loops : 0);
        idlerStart = append(idlerStart, element.centre);
        idlerEnd = append(idlerEnd, element.centre);
    }

    var layout = [];
    for (var iteration = 0; iteration < LAYOUT_ITERATIONS; iteration += 1)
    {
        var startZ = [];
        var endZ = [];
        for (var i = 0; i < count; i += 1)
        {
            if (elements[i].isSpiral)
            {
                const start = elements[i].centre - elements[i].lead * turns[i] / 2;
                startZ = append(startZ, start);
                endZ = append(endZ, start + elements[i].lead * turns[i]);
            }
            else
            {
                startZ = append(startZ, idlerStart[i]);
                endZ = append(endZ, idlerEnd[i]);
            }
        }
        var lines = [];
        for (var i = 0; i < count; i += 1)
        {
            const j = (i + 1) % count;
            lines = append(lines, ropeLine(elements[i], endZ[i], elements[j], startZ[j]));
        }
        var arrivePoints = [];
        var leavePoints = [];
        for (var i = 0; i < count; i += 1)
        {
            arrivePoints = append(arrivePoints, surfacePoint(elements[i].roller, lines[(i + count - 1) % count].toRadial, startZ[i]));
            leavePoints = append(leavePoints, surfacePoint(elements[i].roller, lines[i].fromRadial, endZ[i]));
        }

        layout = [];
        var turnChange = 0;
        var heightChange = 0;
        for (var i = 0; i < count; i += 1)
        {
            const arriving = lines[(i + count - 1) % count].toRadial;
            const fraction = turnFraction(elements[i].roller.axis, arriving, lines[i].fromRadial, elements[i].sigma);
            const newTurns = elements[i].isSpiral ? matchTurns(elements[i].loops, fraction) : fraction;
            turnChange += abs(newTurns - turns[i]);
            // Spiral heights were laid out with the old count; an idler's arc does not move its heights.
            layout = append(layout, {
                        "radial" : arriving, "startZ" : startZ[i], "rise" : endZ[i] - startZ[i],
                        "turns" : elements[i].isSpiral ? turns[i] : newTurns
                    });
            turns[i] = newTurns;
            if (!elements[i].isSpiral)
            {
                const heights = idlerHeights(elements[i].roller, leavePoints[(i + count - 1) % count], arrivePoints[i],
                    leavePoints[i], arrivePoints[(i + 1) % count], newTurns);
                heightChange += abs(heights[0] - idlerStart[i]) + abs(heights[1] - idlerEnd[i]);
                idlerStart[i] = heights[0];
                idlerEnd[i] = heights[1];
            }
        }
        if (turnChange < TURNS_TOLERANCE && heightChange < HEIGHT_TOLERANCE)
            break;
    }
    return layout;
}

/**
 * Rope heights where it arrives on and leaves an idler, so that the rope runs straight when the
 * idler's cylinder is unrolled: it keeps the same slope along the idler axis on the incoming line,
 * around the idler and on the outgoing line (the path a tight rope takes around a post).
 */
function idlerHeights(roller is map, before is Vector, arrive is Vector, leave is Vector, after is Vector, turns is number) returns array
{
    const axis = roller.axis;
    const inRun = flatLength(arrive - before, axis);
    const arc = 2 * PI * roller.radius * turns;
    const outRun = flatLength(after - leave, axis);
    const total = inRun + arc + outRun;
    const heightBefore = dot(before - roller.origin, axis);
    const heightAfter = dot(after - roller.origin, axis);
    if (total < LENGTH_TOLERANCE)
        return [heightBefore, heightBefore];
    return [heightBefore + (heightAfter - heightBefore) * inRun / total,
            heightBefore + (heightAfter - heightBefore) * (inRun + arc) / total];
}

/** Length of a vector across an axis (its axial part removed). */
function flatLength(v is Vector, axis is Vector) returns number
{
    return norm(v - axis * dot(v, axis));
}

// ---------------------------------------------------------------------------------------------
// Spline points
// ---------------------------------------------------------------------------------------------

/** Points along one wrap from where the rope arrives, `turns` turns long, rising `rise` along the axis. */
function wrapPoints(element is map, radial is Vector, startZ is number, turns is number, rise is number) returns array
{
    const roller = element.roller;
    const segments = ceil(turns * SAMPLES_PER_TURN);
    var points = [surfacePoint(roller, radial, startZ)];
    for (var i = 1; i <= segments; i += 1)
    {
        const s = turns * i / segments;
        const angle = 2 * PI * element.sigma * s * radian;
        const direction = radial * cos(angle) + cross(roller.axis, radial) * sin(angle);
        points = append(points, surfacePoint(roller, direction, startZ + rise * i / segments));
    }
    return points;
}

/** Points strictly between two line ends. */
function linePoints(from is Vector, to is Vector, spacing is number) returns array
{
    const segments = min(max(ceil(norm(to - from) / spacing), MIN_LINE_SEGMENTS), MAX_LINE_SEGMENTS);
    var points = [];
    for (var j = 1; j < segments; j += 1)
        points = append(points, from + (to - from) * (j / segments));
    return points;
}

/**
 * Closed loop through every wrap and line. The list starts and ends at the middle of the line
 * leaving roller A, so the spline seam is on a straight piece.
 */
function ropePoints(elements is array, layout is array) returns array
{
    const count = size(elements);
    var smallestRadius = elements[0].roller.radius;
    var wraps = [];
    for (var i = 0; i < count; i += 1)
    {
        smallestRadius = min(smallestRadius, elements[i].roller.radius);
        wraps = append(wraps, wrapPoints(elements[i], layout[i].radial, layout[i].startZ, layout[i].turns, layout[i].rise));
    }
    const spacing = 2 * PI * smallestRadius / SAMPLES_PER_TURN;

    var lines = [];
    for (var i = 0; i < count; i += 1)
    {
        const wrap = wraps[i];
        lines = append(lines, linePoints(wrap[size(wrap) - 1], wraps[(i + 1) % count][0], spacing));
    }

    const firstLine = lines[0];
    const half = floor(size(firstLine) / 2);
    var loop = subArray(firstLine, half, size(firstLine));
    for (var i = 1; i < count; i += 1)
        loop = concatenateArrays([loop, wraps[i], lines[i]]);
    loop = concatenateArrays([loop, wraps[0], subArray(firstLine, 0, half), [firstLine[half]]]);

    var withUnits = [];
    for (var point in loop)
        withUnits = append(withUnits, point * meter);
    return withUnits;
}
