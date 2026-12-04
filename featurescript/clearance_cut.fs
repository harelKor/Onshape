FeatureScript 3132;
// Header/std version are rewritten by push_feature_studio to match the target Feature Studio.
import(path : "onshape/std/common.fs", version : "3132.0");

/**
 * Clearance Cut: cuts the outline of selected faces out of other parts, with a clearance offset,
 * so the part (servo, horn, bearing, motor boss...) doesn't interfere.
 *
 * Select faces whose edges, seen along the cut direction, make a closed shape — e.g. a servo
 * horn's half-round face and the flat faces that close it. They don't have to touch. Then:
 *  1. Every edge of the selected faces is projected onto a sketch plane perpendicular to the cut
 *     direction (edges along the direction become points and are dropped).
 *  2. Like a sketch, the projected curves form regions: the parts of the edges that close a loop
 *     make regions, loose ends don't. All closed regions are extruded.
 *  3. The side walls are pushed out by the offset (the clearance all around).
 *  4. The ends work like a normal extrude: direction 1 (away from the part; flip to reverse) with
 *     Blind (depth past the faces), Up to vertex / face or Through all, and optionally a second
 *     direction. An end with no direction only gets the offset.
 *  5. The tool is subtracted from the parts to cut. The selected part is never changed.
 *
 * Cut direction: the "Direction" input if set; otherwise the axis of a round selected face, or
 * the line that the flat selected faces' normals are all perpendicular to.
 */

export enum ClearanceCutEnd
{
    annotation { "Name" : "Blind" }
    BLIND,
    annotation { "Name" : "Up to vertex / face" }
    UP_TO,
    annotation { "Name" : "Through all" }
    THROUGH_ALL
}

const OFFSET_BOUNDS = { (meter) : [0, 0.0003, 0.05], (millimeter) : 0.3, (inch) : 0.012 } as LengthBoundSpec;
const DEPTH_BOUNDS = { (meter) : [0, 0.01, 10], (millimeter) : 10, (inch) : 0.4 } as LengthBoundSpec;

/** Extra length past the target's far side for "Through all", so the cut never leaves a skin. */
const THROUGH_MARGIN = 1 * millimeter;
/** |normal . axis| above this marks a face of the tool as an end cap rather than a side wall. */
const CAP_NORMAL_DOT = 0.7;
/** Projected curves shorter than this are dropped (edges running along the cut direction). */
const MIN_CURVE_LENGTH = 0.01 * millimeter;
/** Points sampled along a projected curve that isn't a line or a circle. */
const SPLINE_SAMPLES = 16;

annotation { "Feature Type Name" : "Clearance Cut",
             "Feature Type Description" : "Cuts the closed outline formed by selected faces out of other parts, with a clearance offset." }
export const clearanceCut = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Outline faces",
                     "Description" : "Faces whose edges, seen along the cut direction, form a closed shape (e.g. a horn's round face and flat sides).",
                     "Filter" : EntityType.FACE && ConstructionObject.NO && SketchObject.NO }
        definition.faces is Query;

        annotation { "Name" : "Parts to cut", "Filter" : EntityType.BODY && BodyType.SOLID }
        definition.targets is Query;

        annotation { "Name" : "Direction", "Description" : "Optional: cut direction (flat face, straight edge, axis or mate connector)",
                     "Filter" : QueryFilterCompound.ALLOWS_DIRECTION, "MaxNumberOfPicks" : 1 }
        definition.direction is Query;

        annotation { "Name" : "Offset", "Description" : "Clearance added all around the shape" }
        isLength(definition.offset, OFFSET_BOUNDS);

        annotation { "Name" : "End type" }
        definition.endType is ClearanceCutEnd;

        annotation { "Name" : "Opposite direction", "UIHint" : UIHint.OPPOSITE_DIRECTION }
        definition.flip is boolean;

        if (definition.endType == ClearanceCutEnd.BLIND)
        {
            annotation { "Name" : "Depth", "Description" : "Cut depth past the end of the selected faces" }
            isLength(definition.depth, DEPTH_BOUNDS);
        }
        else if (definition.endType == ClearanceCutEnd.UP_TO)
        {
            annotation { "Name" : "Up to entity", "Filter" : EntityType.VERTEX || EntityType.FACE || BodyType.MATE_CONNECTOR,
                         "MaxNumberOfPicks" : 1 }
            definition.endEntity is Query;
        }

        annotation { "Name" : "Second direction", "Description" : "Off: the other end only gets the clearance offset" }
        definition.hasSecondDirection is boolean;

        if (definition.hasSecondDirection)
        {
            annotation { "Name" : "Second end type" }
            definition.secondEndType is ClearanceCutEnd;

            if (definition.secondEndType == ClearanceCutEnd.BLIND)
            {
                annotation { "Name" : "Second depth", "Description" : "Cut depth past the other end of the selected faces" }
                isLength(definition.secondDepth, DEPTH_BOUNDS);
            }
            else if (definition.secondEndType == ClearanceCutEnd.UP_TO)
            {
                annotation { "Name" : "Second up to entity",
                             "Filter" : EntityType.VERTEX || EntityType.FACE || BodyType.MATE_CONNECTOR,
                             "MaxNumberOfPicks" : 1 }
                definition.secondEndEntity is Query;
            }
        }
    }
    {
        if (isQueryEmpty(context, definition.faces))
            throw regenError("Select the faces that outline the shape.", ["faces"]);
        if (isQueryEmpty(context, definition.targets))
            throw regenError("Select the parts to cut.", ["targets"]);
        if (definition.endType == ClearanceCutEnd.UP_TO && isQueryEmpty(context, definition.endEntity))
            throw regenError("Select a vertex or face to cut up to.", ["endEntity"]);
        if (definition.hasSecondDirection && definition.secondEndType == ClearanceCutEnd.UP_TO &&
            isQueryEmpty(context, definition.secondEndEntity))
            throw regenError("Select a vertex or face to cut up to.", ["secondEndEntity"]);

        // Cut direction: given, or inferred and pointed away from the part; then flipped if asked.
        const hasDirection = !isQueryEmpty(context, definition.direction);
        var axis = hasDirection ? extractDirection(context, definition.direction) : inferDirection(context, definition.faces);
        if (axis == undefined)
            throw regenError("Couldn't work out the cut direction from these faces. Pick a Direction.", ["direction"]);
        if (!hasDirection)
            axis = awayFromPart(context, definition.faces, axis);
        if (definition.flip)
            axis = -axis;

        // Extent of the faces along the axis: zMin (back) to zMax (front, direction 1 side).
        const frame = coordSystem(WORLD_ORIGIN, perpendicularVector(axis), axis);
        const faceBox = evBox3d(context, { "topology" : definition.faces, "cSys" : frame, "tight" : true });
        const zMin = faceBox.minCorner[2];
        const zMax = faceBox.maxCorner[2];
        const center = (faceBox.minCorner + faceBox.maxCorner) / 2;
        const frontPoint = toWorld(frame, vector(center[0], center[1], zMax));
        const backPoint = toWorld(frame, vector(center[0], center[1], zMin));

        const firstEnd = { "kind" : definition.endType, "depth" : definition.depth, "entity" : definition.endEntity };
        var secondEnd = { "kind" : undefined };
        if (definition.hasSecondDirection)
            secondEnd = { "kind" : definition.secondEndType, "depth" : definition.secondDepth, "entity" : definition.secondEndEntity };
        var front;
        var back;
        try
        {
            front = endDistance(context, firstEnd, frontPoint, axis, definition.targets, definition.offset);
        }
        catch (error)
        {
            throw regenError("Couldn't reach the up-to entity: " ~ describeError(error), ["endEntity"]);
        }
        try
        {
            back = endDistance(context, secondEnd, backPoint, -axis, definition.targets, definition.offset);
        }
        catch (error)
        {
            throw regenError("Couldn't reach the second up-to entity: " ~ describeError(error), ["secondEndEntity"]);
        }
        const start = zMin - back;
        const length = zMax + front - start;
        if (length <= TOLERANCE.zeroLength * meter)
            throw regenError("The cut ends cross each other: check the depths / up-to entities.", ["endEntity"]);

        // 1-2. Project the faces' edges into a sketch at the back end and extrude its closed regions.
        const sketchPlane = plane(toWorld(frame, vector(center[0], center[1], start)), axis, frame.xAxis);
        const sketch = newSketchOnPlane(context, id + "sketch", { "sketchPlane" : sketchPlane });
        const curveCount = projectEdges(context, sketch, sketchPlane,
            qAdjacent(definition.faces, AdjacencyType.EDGE, EntityType.EDGE));
        skSolve(sketch);
        if (curveCount == 0)
            throw regenError("The faces have no edges across the cut direction. Check the Direction.", ["faces"], definition.faces);

        const regions = qSketchRegion(id + "sketch");
        if (isQueryEmpty(context, regions))
            throw regenError("The faces' edges don't close a loop when seen along the cut direction.", ["faces"], definition.faces);
        opExtrude(context, id + "tool", {
                    "entities" : regions,
                    "direction" : axis,
                    "endBound" : BoundingType.BLIND,
                    "endDepth" : length
                });
        opDeleteBodies(context, id + "deleteSketch", { "entities" : qCreatedBy(id + "sketch", EntityType.BODY) });
        const tools = qCreatedBy(id + "tool", EntityType.BODY);

        // 3. Clearance on the side walls.
        if (definition.offset > TOLERANCE.zeroLength * meter)
        {
            var sides = [];
            for (var tool in evaluateQuery(context, tools))
                sides = concatenateArrays([sides, sideFaces(context, tool, axis)]);
            if (size(sides) > 0)
            {
                try
                {
                    opOffsetFace(context, id + "offsetSides", {
                                "moveFaces" : qUnion(sides),
                                "offsetDistance" : definition.offset
                            });
                }
                catch (error)
                {
                    throw regenError("Couldn't add the offset to the outline: " ~ describeError(error), ["offset"]);
                }
            }
        }

        // 5. Cut.
        opBoolean(context, id + "cut", {
                    "tools" : tools,
                    "targets" : definition.targets,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
    }, { "direction" : qNothing(), "offset" : 0.3 * millimeter, "endType" : ClearanceCutEnd.THROUGH_ALL, "flip" : false,
         "depth" : 10 * millimeter, "endEntity" : qNothing(), "hasSecondDirection" : false,
         "secondEndType" : ClearanceCutEnd.BLIND, "secondDepth" : 10 * millimeter, "secondEndEntity" : qNothing() });

/**
 * Cut direction from the faces: the axis of a round face, or the line that all flat faces'
 * normals are perpendicular to (side walls), or the normal if they're all parallel.
 */
function inferDirection(context is Context, faces is Query)
{
    var normals = [];
    for (var face in evaluateQuery(context, faces))
    {
        var facePlane = undefined;
        try silent
        {
            facePlane = evPlane(context, { "face" : face });
        }
        if (facePlane != undefined)
        {
            normals = append(normals, facePlane.normal);
            continue;
        }
        var faceAxis = undefined;
        try silent
        {
            faceAxis = evAxis(context, { "axis" : face });
        }
        if (faceAxis != undefined)
            return faceAxis.direction;
    }
    if (size(normals) == 0)
        return undefined;
    for (var i = 1; i < size(normals); i += 1)
    {
        const across = cross(normals[0], normals[i]);
        if (norm(across) > TOLERANCE.zeroAngle)
            return normalize(across);
    }
    return normals[0];
}

/** Flip the axis so it points to the side the faces' parts stick out least past the faces (away from the part). */
function awayFromPart(context is Context, faces is Query, axis is Vector) returns Vector
{
    const owners = qOwnerBody(faces);
    const forward = coordSystem(WORLD_ORIGIN, perpendicularVector(axis), axis);
    const backward = coordSystem(WORLD_ORIGIN, perpendicularVector(-axis), -axis);
    const facesFwd = evBox3d(context, { "topology" : faces, "cSys" : forward, "tight" : true }).maxCorner[2];
    const facesBack = evBox3d(context, { "topology" : faces, "cSys" : backward, "tight" : true }).maxCorner[2];
    const partFwd = evBox3d(context, { "topology" : owners, "cSys" : forward, "tight" : true }).maxCorner[2];
    const partBack = evBox3d(context, { "topology" : owners, "cSys" : backward, "tight" : true }).maxCorner[2];
    if (partBack - facesBack < partFwd - facesFwd)
        return -axis;
    return axis;
}

/**
 * Project edges onto the sketch plane as sketch curves; skip ones that collapse to a point and
 * duplicates (e.g. the front and back edge of a side wall). Returns how many curves were added.
 */
function projectEdges(context is Context, sketch is Sketch, sketchPlane is Plane, edges is Query) returns number
{
    var seen = {};
    var count = 0;
    for (var edge in evaluateQuery(context, edges))
    {
        const ends = evEdgeTangentLines(context, { "edge" : edge, "parameters" : [0, 0.5, 1] });
        const a = worldToPlane(sketchPlane, ends[0].origin);
        const m = worldToPlane(sketchPlane, ends[1].origin);
        const b = worldToPlane(sketchPlane, ends[2].origin);
        if (norm(a - m) < MIN_CURVE_LENGTH && norm(b - m) < MIN_CURVE_LENGTH)
            continue; // runs along the cut direction

        const keyAB = pointKey(a) ~ "|" ~ pointKey(m) ~ "|" ~ pointKey(b);
        const keyBA = pointKey(b) ~ "|" ~ pointKey(m) ~ "|" ~ pointKey(a);
        if (seen[keyAB] == true || seen[keyBA] == true)
            continue;
        seen[keyAB] = true;

        const curveId = "c" ~ count;
        const isClosed = norm(a - b) < MIN_CURVE_LENGTH;
        const curve = evCurveDefinition(context, { "edge" : edge });
        if (curve is Line)
        {
            skLineSegment(sketch, curveId, { "start" : a, "end" : b });
        }
        else if (curve is Circle && abs(dot(curve.coordSystem.zAxis, sketchPlane.normal)) > 1 - TOLERANCE.zeroAngle)
        {
            if (isClosed)
                skCircle(sketch, curveId, { "center" : worldToPlane(sketchPlane, curve.coordSystem.origin), "radius" : curve.radius });
            else
                skArc(sketch, curveId, { "start" : a, "mid" : m, "end" : b });
        }
        else
        {
            var parameters = [];
            for (var i = 0; i <= SPLINE_SAMPLES; i += 1)
                parameters = append(parameters, i / SPLINE_SAMPLES);
            var points = [];
            for (var tangent in evEdgeTangentLines(context, { "edge" : edge, "parameters" : parameters }))
                points = append(points, worldToPlane(sketchPlane, tangent.origin));
            skFitSpline(sketch, curveId, { "points" : points });
        }
        count += 1;
    }
    return count;
}

/** Text key for a projected point, rounded so coincident curves match. */
function pointKey(p is Vector) returns string
{
    return toString(round(p[0] / MIN_CURVE_LENGTH)) ~ "," ~ toString(round(p[1] / MIN_CURVE_LENGTH));
}

/**
 * How far past the faces one end of the cut goes, along `direction` from `point`.
 * end.kind undefined (no direction on this side) gives just the clearance offset.
 */
function endDistance(context is Context, end is map, point is Vector, direction is Vector, targets is Query,
    offset is ValueWithUnits) returns ValueWithUnits
{
    if (end.kind == undefined)
        return offset;
    if (end.kind == ClearanceCutEnd.BLIND)
        return end.depth;
    if (end.kind == ClearanceCutEnd.THROUGH_ALL)
    {
        const frame = coordSystem(point, perpendicularVector(direction), direction);
        const reach = evBox3d(context, { "topology" : targets, "cSys" : frame, "tight" : true }).maxCorner[2];
        return max(offset, reach + THROUGH_MARGIN);
    }
    return distanceToEntity(context, end.entity, point, direction);
}

/** Distance along the ray (origin, direction) to a vertex, plane / planar face, mate connector or other face. */
function distanceToEntity(context is Context, entity is Query, origin is Vector, direction is Vector) returns ValueWithUnits
{
    if (!isQueryEmpty(context, qEntityFilter(entity, EntityType.VERTEX)))
        return dot(evVertexPoint(context, { "vertex" : entity }) - origin, direction);

    var target = undefined;
    if (!isQueryEmpty(context, qBodyType(entity, BodyType.MATE_CONNECTOR)))
    {
        const connector = evMateConnector(context, { "mateConnector" : entity });
        target = plane(connector.origin, connector.zAxis);
    }
    else
    {
        try silent
        {
            target = evPlane(context, { "face" : entity });
        }
    }
    if (target != undefined)
    {
        const facing = dot(direction, target.normal);
        if (abs(facing) < TOLERANCE.zeroAngle)
            throw "the up-to plane is parallel to the cut direction";
        return dot(target.origin - origin, target.normal) / facing;
    }

    // Curved face: stop at its nearest point along the direction.
    const frame = coordSystem(origin, perpendicularVector(direction), direction);
    return evBox3d(context, { "topology" : entity, "cSys" : frame, "tight" : true }).minCorner[2];
}

/** Faces of a tool body that run along the axis (its side walls, not its end caps). */
function sideFaces(context is Context, tool is Query, axis is Vector) returns array
{
    var result = [];
    for (var face in evaluateQuery(context, qOwnedByBody(tool, EntityType.FACE)))
    {
        const normal = evFaceTangentPlane(context, { "face" : face, "parameter" : vector(0.5, 0.5) }).normal;
        if (abs(dot(normal, axis)) < CAP_NORMAL_DOT)
            result = append(result, face);
    }
    return result;
}

/** Readable text for a caught error (an op's error map or a thrown string). */
function describeError(error) returns string
{
    if (error is map && error.message != undefined)
        return toString(error.message);
    return toString(error);
}
