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
 *  - Each line leaves one roller and arrives on the other tangent to both cylinders, so roller
 *    axes can be at any angle: parallel rollers, or a horizontal and a vertical roller where the
 *    lines run diagonally to change the spinning axis.
 *  - Line contact points are fixed by the geometry, so the loops are rounded to the nearest
 *    count that joins both lines; the feature reports the loops it used.
 *
 * The centreline is one closed fitted spline (spirals sampled SAMPLES_PER_TURN times per turn),
 * so the joins between spirals and lines are smooth and the sweep is a single clean body.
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
const SAMPLES_PER_TURN = 36;   // spline points per spiral turn
const MIN_LINE_SEGMENTS = 2;   // so every line has a midpoint (the spline seam sits there)
const MAX_LINE_SEGMENTS = 200; // spline points along each straight rope line
const TANGENT_ITERATIONS = 100;
const LAYOUT_ITERATIONS = 20;
const LENGTH_TOLERANCE = 1e-10; // metres
const TURNS_TOLERANCE = 1e-9;

annotation { "Feature Type Name" : "Capstan Rope",
             "Feature Type Description" : "Closed rope loop of a two-roller capstan: a spiral on each roller joined by two tangent lines. Rollers may be parallel or at an angle." }
export const capstanRope = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Roller A", "Filter" : (EntityType.FACE && GeometryType.CYLINDER) || (EntityType.EDGE && (GeometryType.CIRCLE || GeometryType.ARC)), "MaxNumberOfPicks" : 1 }
        definition.rollerA is Query;

        annotation { "Name" : "Roller B", "Filter" : (EntityType.FACE && GeometryType.CYLINDER) || (EntityType.EDGE && (GeometryType.CIRCLE || GeometryType.ARC)), "MaxNumberOfPicks" : 1 }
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

        annotation { "Name" : "Path only (no solid)", "Description" : "Make just the centreline curve; faster to rebuild" }
        definition.pathOnly is boolean;
    }
    {
        const ropeDiameter = definition.ropeDiameter / meter;
        const pitch = ropeDiameter + definition.wrapGap / meter;
        const ropeOffset = definition.diameterType == CapstanDiameterType.SURFACE ? ropeDiameter / 2 : 0;

        const rollerA = evRoller(context, definition.rollerA, "rollerA", ropeOffset);
        const rollerB = evRoller(context, definition.rollerB, "rollerB", ropeOffset);
        for (var roller in [[rollerA, "rollerA"], [rollerB, "rollerB"]])
        {
            if (roller[0].radius <= ropeDiameter / 2)
                throw regenError("Roller is too small for this rope: its pitch radius must be larger than the rope radius.", [roller[1], "ropeDiameter"]);
        }

        const spiralA = {
                "roller" : rollerA, "field" : "rollerA", "centre" : rollerA.axialMid + definition.offsetA / meter,
                "sigma" : definition.flipSideA ? -1 : 1, "eta" : definition.flipSpiralA ? -1 : 1 };
        const spiralB = {
                "roller" : rollerB, "field" : "rollerB", "centre" : rollerB.axialMid + definition.offsetB / meter,
                "sigma" : definition.flipSideB ? -1 : 1, "eta" : definition.flipSpiralB ? -1 : 1 };

        const layout = solveLayout(spiralA, spiralB, definition.loopsA, definition.loopsB, pitch);
        const points = ropePoints(spiralA, spiralB, layout, pitch);

        opFitSpline(context, id + "path", { "points" : points });
        const path = qCreatedBy(id + "path", EntityType.EDGE);
        const ropeLength = evLength(context, { "entities" : path });

        if (!definition.pathOnly)
        {
            const start = evEdgeTangentLine(context, { "edge" : path, "parameter" : 0 });
            const sketch = newSketchOnPlane(context, id + "profile", { "sketchPlane" : plane(start.origin, start.direction) });
            skCircle(sketch, "rope", { "center" : vector(0, 0) * meter, "radius" : definition.ropeDiameter / 2 });
            skSolve(sketch);
            try
            {
                opSweep(context, id + "sweep", { "profiles" : qSketchRegion(id + "profile"), "path" : path });
            }
            catch (error)
            {
                throw regenError("Could not sweep the rope; loops or lines may be touching. Increase Gap between loops or flip a wrap side.", ["wrapGap"]);
            }
            opDeleteBodies(context, id + "cleanup", {
                        "entities" : qUnion([qCreatedBy(id + "profile", EntityType.BODY), qCreatedBy(id + "path", EntityType.BODY)])
                    });
        }

        reportFeatureInfo(context, id, "Rope length " ~ roundToPrecision(ropeLength / millimeter, 1) ~ " mm. Loops used: A " ~
                roundToPrecision(layout.turnsA, 2) ~ ", B " ~ roundToPrecision(layout.turnsB, 2) ~ ".");
    }, { "flipSideA" : false, "flipSpiralA" : false, "flipSideB" : false, "flipSpiralB" : false,
         "pathOnly" : false, "diameterType" : CapstanDiameterType.PITCH });

// ---------------------------------------------------------------------------------------------
// Geometry (all unitless metres; z = position along a roller's axis from its origin)
// ---------------------------------------------------------------------------------------------

/** Axis, origin, rope-centre radius and the axial middle of the selected face (0 for an edge). */
function evRoller(context is Context, roller is Query, field is string, ropeOffset is number) returns map
{
    if (isQueryEmpty(context, roller))
        throw regenError("Select a roller (cylindrical face or circular edge).", [field]);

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
            "radius" : radius / meter + ropeOffset,
            "axialMid" : axialMid
        };
}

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
        throw regenError("A rope line would pass through a roller. Move the rollers apart, change the loops or flip a wrap side.", [field]);
    const toward = across / distance;
    const ratio = roller.radius / distance;
    return toward * ratio + cross(roller.axis, toward) * (sign * sqrt(1 - ratio ^ 2));
}

/** Straight rope line leaving spiral `from` at height fromZ and arriving on `to` at height toZ. */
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

/** Turns (0..1) from radial `start` to radial `end`, going the spiral's way around. */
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
 * the loop counts depend on where the lines touch. Iterate until both agree.
 */
function solveLayout(spiralA is map, spiralB is map, loopsA is number, loopsB is number, pitch is number) returns map
{
    var turnsA = loopsA;
    var turnsB = loopsB;
    var layout;
    for (var i = 0; i < LAYOUT_ITERATIONS; i += 1)
    {
        const startA = spiralA.centre - spiralA.eta * pitch * turnsA / 2;
        const startB = spiralB.centre - spiralB.eta * pitch * turnsB / 2;
        const line1 = ropeLine(spiralA, startA + spiralA.eta * pitch * turnsA, spiralB, startB);
        const line2 = ropeLine(spiralB, startB + spiralB.eta * pitch * turnsB, spiralA, startA);
        layout = {
                "turnsA" : turnsA, "turnsB" : turnsB, "startA" : startA, "startB" : startB,
                "radialA" : line2.toRadial, "radialB" : line1.toRadial
            };
        const newA = matchTurns(loopsA, turnFraction(spiralA.roller.axis, line2.toRadial, line1.fromRadial, spiralA.sigma));
        const newB = matchTurns(loopsB, turnFraction(spiralB.roller.axis, line1.toRadial, line2.fromRadial, spiralB.sigma));
        const change = abs(newA - turnsA) + abs(newB - turnsB);
        turnsA = newA;
        turnsB = newB;
        if (change < TURNS_TOLERANCE)
            break;
    }
    return layout;
}

/** Points on a spiral from its start, `turns` turns long. */
function spiralPoints(spiral is map, radial is Vector, startZ is number, pitch is number, turns is number) returns array
{
    const roller = spiral.roller;
    const segments = ceil(turns * SAMPLES_PER_TURN);
    var points = [surfacePoint(roller, radial, startZ)];
    for (var i = 1; i <= segments; i += 1)
    {
        const s = turns * i / segments;
        const angle = 2 * PI * spiral.sigma * s * radian;
        const direction = radial * cos(angle) + cross(roller.axis, radial) * sin(angle);
        points = append(points, surfacePoint(roller, direction, startZ + spiral.eta * pitch * s));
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
 * Closed loop: spiral A, line 1, spiral B, line 2. The list starts and ends at the middle of
 * line 1, so the spline seam is on a straight piece.
 */
function ropePoints(spiralA is map, spiralB is map, layout is map, pitch is number) returns array
{
    const pointsA = spiralPoints(spiralA, layout.radialA, layout.startA, pitch, layout.turnsA);
    const pointsB = spiralPoints(spiralB, layout.radialB, layout.startB, pitch, layout.turnsB);
    const spacing = 2 * PI * min(spiralA.roller.radius, spiralB.roller.radius) / SAMPLES_PER_TURN;
    const line1 = linePoints(pointsA[size(pointsA) - 1], pointsB[0], spacing);
    const line2 = linePoints(pointsB[size(pointsB) - 1], pointsA[0], spacing);

    const half = floor(size(line1) / 2);
    const loop = concatenateArrays([
                subArray(line1, half, size(line1)), pointsB, line2, pointsA, subArray(line1, 0, half),
                [line1[half]]
            ]);

    var withUnits = [];
    for (var point in loop)
        withUnits = append(withUnits, point * meter);
    return withUnits;
}
