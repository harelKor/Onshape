FeatureScript 3132;
// Header/std version are rewritten by push_feature_studio to match the target Feature Studio.
import(path : "onshape/std/common.fs", version : "3132.0");

/**
 * Capstan Rope: builds the rope of a two-roller capstan without modelling the drum spiral.
 *
 * Select two rollers (cylindrical faces or circular edges) that stand for the rope's pitch
 * diameter. The rope wraps Loops A turns in a spiral on roller A, leaves it along a straight
 * line tangent to both spirals, and wraps Loops B turns on roller B.
 *
 * Roller axes can be at any angle:
 *  - Parallel axes (two horizontal rollers): the line is the belt tangent between the two
 *    circles. Axial offset A/B slide each spiral along its roller, so the line can run diagonally.
 *  - Non-parallel axes (horizontal + vertical roller): the rope line has to run along both
 *    spirals' tangent, which fixes where it touches each roller. The axial offsets are not used;
 *    the feature reports where the spirals ended up so the rollers can be placed to match.
 *
 * The centreline is one fitted spline (the spirals are sampled SAMPLES_PER_TURN times per turn),
 * so the joins between spiral and line are smooth and the sweep is a single clean body.
 */

export enum CapstanDiameterType
{
    annotation { "Name" : "Pitch diameter (rope centre)" } PITCH,
    annotation { "Name" : "Drum surface (rope sits on it)" } SURFACE
}

const ROPE_DIAMETER_BOUNDS = { (meter) : [0.0001, 0.003, 0.05], (millimeter) : 3, (inch) : 0.125 } as LengthBoundSpec;
const WRAP_GAP_BOUNDS = { (meter) : [0, 0.0005, 0.05], (millimeter) : 0.5, (inch) : 0.02 } as LengthBoundSpec;
const LOOPS_BOUNDS = { (unitless) : [0, 3, 200] } as RealBoundSpec;

// Path sampling and numeric tolerances (not user inputs).
const SAMPLES_PER_TURN = 36;          // spline points per spiral turn
const MAX_LINE_SAMPLES = 200;         // spline points along the straight rope line
const PARALLEL_AXIS_TOLERANCE = 1e-6; // 1 - |cos(angle between axes)| for "parallel"
const LENGTH_TOLERANCE = 1e-7;        // metres
const SOLVE_TOLERANCE = 1e-9;

annotation { "Feature Type Name" : "Capstan Rope",
             "Feature Type Description" : "Rope path of a two-roller capstan: spiral wraps on each roller joined by a tangent line. Rollers may be parallel or at an angle." }
export const capstanRope = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Roller A (rope starts here)",
                     "Filter" : (EntityType.FACE && GeometryType.CYLINDER) || (EntityType.EDGE && (GeometryType.CIRCLE || GeometryType.ARC)),
                     "MaxNumberOfPicks" : 1 }
        definition.rollerA is Query;

        annotation { "Name" : "Roller B (rope ends here)",
                     "Filter" : (EntityType.FACE && GeometryType.CYLINDER) || (EntityType.EDGE && (GeometryType.CIRCLE || GeometryType.ARC)),
                     "MaxNumberOfPicks" : 1 }
        definition.rollerB is Query;

        annotation { "Name" : "Selected diameter is", "Default" : CapstanDiameterType.PITCH }
        definition.diameterType is CapstanDiameterType;

        annotation { "Name" : "Rope diameter", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.ropeDiameter, ROPE_DIAMETER_BOUNDS);

        annotation { "Name" : "Gap between loops", "Description" : "Spiral pitch = rope diameter + this gap",
                     "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        isLength(definition.wrapGap, WRAP_GAP_BOUNDS);

        annotation { "Name" : "Loops on roller A", "Description" : "Turns of rope on roller A (fractions allowed)" }
        isReal(definition.loopsA, LOOPS_BOUNDS);

        annotation { "Name" : "Loops on roller B", "Description" : "Turns of rope on roller B (fractions allowed)" }
        isReal(definition.loopsB, LOOPS_BOUNDS);

        annotation { "Name" : "Flip wrap side A", "Description" : "Rope goes around roller A the other way" }
        definition.flipSideA is boolean;

        annotation { "Name" : "Flip spiral direction A", "Description" : "Spiral on roller A advances the other way along the axis" }
        definition.flipSpiralA is boolean;

        annotation { "Name" : "Flip wrap side B", "Description" : "Rope goes around roller B the other way" }
        definition.flipSideB is boolean;

        annotation { "Name" : "Flip spiral direction B", "Description" : "Spiral on roller B advances the other way along the axis" }
        definition.flipSpiralB is boolean;

        annotation { "Name" : "Axial offset A", "Description" : "Parallel rollers only: slides spiral A along its roller (0 = centred on the face)" }
        isLength(definition.offsetA, ZERO_DEFAULT_LENGTH_BOUNDS);

        annotation { "Name" : "Axial offset B", "Description" : "Parallel rollers only: slides spiral B along its roller (0 = centred on the face)" }
        isLength(definition.offsetB, ZERO_DEFAULT_LENGTH_BOUNDS);

        annotation { "Name" : "Other tangent line", "Description" : "Angled rollers only: use the second possible rope line" }
        definition.otherSolution is boolean;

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
                "roller" : rollerA, "loops" : definition.loopsA,
                "sigma" : definition.flipSideA ? -1 : 1, "eta" : definition.flipSpiralA ? -1 : 1 };
        const spiralB = {
                "roller" : rollerB, "loops" : definition.loopsB,
                "sigma" : definition.flipSideB ? -1 : 1, "eta" : definition.flipSpiralB ? -1 : 1 };

        const parallel = 1 - abs(dot(rollerA.axis, rollerB.axis)) < PARALLEL_AXIS_TOLERANCE;
        var contact;
        if (parallel)
        {
            contact = parallelContact(spiralA, spiralB, pitch, definition.offsetA / meter, definition.offsetB / meter);
        }
        else
        {
            const candidates = angledContacts(spiralA, spiralB, pitch);
            if (size(candidates) == 0)
                throw regenError("No straight rope line fits these wrap sides. Try Flip wrap side A or B.", ["flipSideA", "flipSideB"]);
            var index = 0;
            if (definition.otherSolution)
            {
                if (size(candidates) > 1)
                    index = 1;
                else
                    reportFeatureWarning(context, id, "There is only one rope line for these wrap sides.");
            }
            contact = candidates[index];
        }

        const points = ropePoints(spiralA, spiralB, contact, pitch);
        if (size(points) < 2)
            throw regenError("Rope path is empty: add loops or move the rollers apart.", ["loopsA", "loopsB"]);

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
                throw regenError("Could not sweep the rope; loops may be touching. Increase Gap between loops.", ["wrapGap"]);
            }
            opDeleteBodies(context, id + "cleanup", {
                        "entities" : qUnion([qCreatedBy(id + "profile", EntityType.BODY), qCreatedBy(id + "path", EntityType.BODY)])
                    });
        }

        var info = "Rope length " ~ roundToPrecision(ropeLength / millimeter, 1) ~ " mm.";
        if (!parallel)
        {
            info = info ~ " Spiral centres from the middle of the selected roller: A " ~
                roundToPrecision(spiralCentre(spiralA, contact.zA, pitch, false) * 1000, 1) ~ " mm, B " ~
                roundToPrecision(spiralCentre(spiralB, contact.zB, pitch, true) * 1000, 1) ~ " mm along the axis.";
        }
        reportFeatureInfo(context, id, info);
    }, { "flipSideA" : false, "flipSpiralA" : false, "flipSideB" : false, "flipSpiralB" : false,
         "otherSolution" : false, "pathOnly" : false, "diameterType" : CapstanDiameterType.PITCH });

// ---------------------------------------------------------------------------------------------
// Geometry (all unitless metres)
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

/** Sine of the spiral's lead angle (how far the rope leans along the axis). */
function leadSine(radius is number, pitch is number) returns number
{
    return pitch / sqrt((2 * PI * radius) ^ 2 + pitch ^ 2);
}

/**
 * Radial direction where a spiral's forward tangent equals `t`.
 * Spiral tangent = cos(lead) * sigma * (axis x radial) + sin(lead) * eta * axis.
 */
function contactRadial(t is Vector, axis is Vector, axialSine is number, sigma is number) returns Vector
{
    const around = (t - axis * axialSine) * (sigma / sqrt(1 - axialSine ^ 2));
    return cross(around, axis);
}

/**
 * Angled axes: rope lines tangent to both spirals. The line direction t satisfies
 * t.axisA = sinA, t.axisB = sinB (each spiral's lead), which gives two directions; the contact
 * heights and line length then come from one 3x3 linear solve. Returns valid lines, shortest first.
 */
function angledContacts(spiralA is map, spiralB is map, pitch is number) returns array
{
    const A = spiralA.roller;
    const B = spiralB.roller;
    const wA = A.axis;
    const wB = B.axis;
    const k = dot(wA, wB);
    const n = cross(wA, wB);
    const n2 = dot(n, n);
    const sA = spiralA.eta * leadSine(A.radius, pitch);
    const sB = spiralB.eta * leadSine(B.radius, pitch);
    const a = (sA - k * sB) / (1 - k * k);
    const b = (sB - k * sA) / (1 - k * k);
    const m = wA * a + wB * b;
    const c2 = (1 - dot(m, m)) / n2;
    if (c2 < 0)
        return [];

    var result = [];
    for (var cSign in [1, -1])
    {
        const c = cSign * sqrt(c2);
        if (abs(c) < SOLVE_TOLERANCE)
            continue;
        const t = m + n * c;
        const rA = contactRadial(t, wA, sA, spiralA.sigma);
        const rB = contactRadial(t, wB, sB, spiralB.sigma);
        // (B.origin + RB rB + zB wB) - (A.origin + RA rA + zA wA) = length * t
        const D = B.origin + rB * B.radius - A.origin - rA * A.radius;
        const denominator = c * n2;
        const lineLength = dot(D, n) / denominator;
        if (lineLength <= LENGTH_TOLERANCE)
            continue;
        result = append(result, {
                    "rA" : rA, "rB" : rB,
                    "zA" : dot(t, cross(D, wB)) / denominator,
                    "zB" : -dot(t, cross(wA, D)) / denominator,
                    "lineLength" : lineLength
                });
    }
    return sort(result, function(x, y) { return x.lineLength - y.lineLength; });
}

/**
 * Parallel axes: 2D belt tangent between the circles (open or crossed depending on the wrap
 * sides), with each spiral centred on its face plus the axial offset.
 */
function parallelContact(spiralA is map, spiralB is map, pitch is number, offsetA is number, offsetB is number) returns map
{
    const A = spiralA.roller;
    const B = spiralB.roller;
    const w = A.axis;
    const sameAxis = dot(A.axis, B.axis) > 0 ? 1 : -1;
    const sigmaA = spiralA.sigma;
    const sigmaB = spiralB.sigma * sameAxis; // B's wrap sense measured about A's axis

    const between = B.origin - A.origin;
    const across = between - w * dot(between, w);
    const distance = norm(across);
    const h = B.radius * sigmaB - A.radius * sigmaA;
    if (distance < LENGTH_TOLERANCE)
        throw regenError("The rollers are on the same axis.", ["rollerA", "rollerB"]);
    if (abs(h) > distance)
        throw regenError("Rollers overlap for this crossed rope. Try Flip wrap side A or B.", ["flipSideA", "flipSideB"]);

    // e is the unit normal of the rope line in the plane of the circles; d = -(w x e) is its direction.
    const g = across / distance;
    const cosBeta = h / distance;
    const e = g * cosBeta + cross(w, g) * sqrt(1 - cosBeta ^ 2);
    return {
            "rA" : e * (-sigmaA),
            "rB" : e * (-sigmaB),
            "zA" : A.axialMid + offsetA + spiralA.eta * pitch * spiralA.loops / 2,
            "zB" : B.axialMid + offsetB - spiralB.eta * pitch * spiralB.loops / 2
        };
}

/** Axial distance from the selected face's middle to the centre of a spiral. */
function spiralCentre(spiral is map, contactZ is number, pitch is number, startsAtContact is boolean) returns number
{
    const half = spiral.eta * pitch * spiral.loops / 2;
    return (startsAtContact ? contactZ + half : contactZ - half) - spiral.roller.axialMid;
}

/** Point on a spiral `turns` turns after (or before, if negative) its contact point. */
function spiralPoint(spiral is map, radial is Vector, contactZ is number, pitch is number, turns is number) returns Vector
{
    const roller = spiral.roller;
    const angle = 2 * PI * spiral.sigma * turns * radian;
    const direction = radial * cos(angle) + cross(roller.axis, radial) * sin(angle);
    return roller.origin + direction * roller.radius + roller.axis * (contactZ + spiral.eta * pitch * turns);
}

/** Spline points: spiral A ending at its contact, the straight line, spiral B from its contact. */
function ropePoints(spiralA is map, spiralB is map, contact is map, pitch is number) returns array
{
    const startA = spiralPoint(spiralA, contact.rA, contact.zA, pitch, 0);
    const startB = spiralPoint(spiralB, contact.rB, contact.zB, pitch, 0);
    var points = [];

    const segmentsA = ceil(spiralA.loops * SAMPLES_PER_TURN);
    for (var i = 0; i < segmentsA; i += 1)
        points = append(points, spiralPoint(spiralA, contact.rA, contact.zA, pitch, -spiralA.loops * (1 - i / segmentsA)));
    points = append(points, startA);

    const lineLength = norm(startB - startA);
    if (lineLength > LENGTH_TOLERANCE)
    {
        const spacing = 2 * PI * min(spiralA.roller.radius, spiralB.roller.radius) / SAMPLES_PER_TURN;
        const segmentsLine = min(max(ceil(lineLength / spacing), 1), MAX_LINE_SAMPLES);
        for (var j = 1; j < segmentsLine; j += 1)
            points = append(points, startA + (startB - startA) * (j / segmentsLine));
        points = append(points, startB);
    }

    const segmentsB = ceil(spiralB.loops * SAMPLES_PER_TURN);
    for (var i = 1; i <= segmentsB; i += 1)
        points = append(points, spiralPoint(spiralB, contact.rB, contact.zB, pitch, spiralB.loops * i / segmentsB));

    var withUnits = [];
    for (var point in points)
        withUnits = append(withUnits, point * meter);
    return withUnits;
}
