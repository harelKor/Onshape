FeatureScript 3083;
import(path : "onshape/std/common.fs", version : "3083.0");

/**
 * Rectangular Revolve: turns each selected sketch rectangle into a solid of revolution
 * about the rectangle's own local X or Y axis through its midpoint.
 *
 * Rectangles may touch or overlap. Onshape splits such sketches into several regions, so the
 * feature rebuilds the original rectangles from the sketch lines and the user only has to
 * pick ANY piece of each rectangle. The results can be merged into one body or kept as
 * separate bodies.
 *
 * How rectangles are recovered from the sketch lines:
 *  - Collinear edges that meet at a vertex belong to the same sketch line.
 *  - A rectangle is four lines meeting at four vertices.
 *  - A candidate that a line cuts clean across, ending on both sides (a T at each end), is
 *    two touching rectangles, not one.
 *  - A candidate whose corner is a crossing of two lines that both continue, and that lies
 *    inside another rectangle, is just a piece of an overlap.
 * Limit: two rectangles overlapping along a shared side line look the same as three touching
 * rectangles; they are built as the three touching pieces.
 */

// Equivalent one-sided profiles avoid the axis-crossing kernel restriction.
export enum RectangleLocalAxis
{
    annotation { "Name" : "X" } X,
    annotation { "Name" : "Y" } Y,
    annotation { "Name" : "Z (normal; not an in-plane axis)" } Z
}

export enum RectangleOffsetType
{
    annotation { "Name" : "Blind" } BLIND,
    annotation { "Name" : "Up to reference" } REFERENCE
}

export enum RectangleResultType
{
    annotation { "Name" : "Separate bodies" } SEPARATE,
    annotation { "Name" : "Merge touching/overlapping" } MERGE
}

// Geometric tolerances for matching sketch points and directions (not user inputs).
const POINT_TOLERANCE = 1e-8 * meter;
const PARALLEL_TOLERANCE = 1e-9;      // 1 - cos(angle) for "same direction"
const PERPENDICULAR_TOLERANCE = 1e-6; // |cos(angle)| for "perpendicular"

// ---------------------------------------------------------------------------------------------
// Sketch line graph (2D, sketch coordinates)
// ---------------------------------------------------------------------------------------------

function toSketch2d(frame is Plane, point is Vector) returns Vector
{
    const delta = point - frame.origin;
    return vector(dot(delta, frame.x), dot(delta, cross(frame.normal, frame.x)));
}

function toWorld3d(frame is Plane, point is Vector) returns Vector
{
    return frame.origin + point[0] * frame.x + point[1] * cross(frame.normal, frame.x);
}

// Every straight edge that bounds a region of the sketch body, as a graph of points and
// directed links { dir, to, length }.
function buildSegmentGraph(context is Context, body is Query, frame is Plane) returns map
{
    const edges = evaluateQuery(context, qGeometry(
                qAdjacent(qOwnedByBody(body, EntityType.FACE), AdjacencyType.EDGE, EntityType.EDGE),
                GeometryType.LINE));
    var points = [];
    var links = [];
    for (var edge in edges)
    {
        const tangents = evEdgeTangentLines(context, { "edge" : edge, "parameters" : [0, 1] });
        var ends = [];
        for (var tangent in tangents)
        {
            const p = toSketch2d(frame, tangent.origin);
            var index = -1;
            for (var k = 0; k < size(points); k += 1)
            {
                if (norm(points[k] - p) < POINT_TOLERANCE)
                {
                    index = k;
                    break;
                }
            }
            if (index == -1)
            {
                points = append(points, p);
                links = append(links, []);
                index = size(points) - 1;
            }
            ends = append(ends, index);
        }
        const length = norm(points[ends[1]] - points[ends[0]]);
        if (ends[0] == ends[1] || length < POINT_TOLERANCE)
            continue;
        const dir = (points[ends[1]] - points[ends[0]]) / length;
        links[ends[0]] = append(links[ends[0]], { "dir" : dir, "to" : ends[1], "length" : length });
        links[ends[1]] = append(links[ends[1]], { "dir" : -dir, "to" : ends[0], "length" : length });
    }
    return { "points" : points, "links" : links };
}

// The edge leaving `vertex` in direction `dir`, or undefined.
function linkAlong(graph is map, vertex is number, dir is Vector)
{
    for (var link in graph.links[vertex])
    {
        if (dot(link.dir, dir) > 1 - PARALLEL_TOLERANCE)
            return link;
    }
    return undefined;
}

// Vertices reached by following the sketch line from `vertex` in direction `dir`,
// with their distance from `vertex`.
function walkLine(graph is map, vertex is number, dir is Vector) returns array
{
    var steps = [];
    var current = vertex;
    var distance = 0 * meter;
    for (var guard = 0; guard < size(graph.points); guard += 1)
    {
        const link = linkAlong(graph, current, dir);
        if (link == undefined)
            break;
        distance += link.length;
        current = link.to;
        steps = append(steps, { "index" : current, "distance" : distance });
    }
    return steps;
}

function stepAt(steps is array, distance is ValueWithUnits) returns number
{
    for (var step in steps)
    {
        if (abs(step.distance - distance) < POINT_TOLERANCE)
            return step.index;
    }
    return -1;
}

// ---------------------------------------------------------------------------------------------
// Rectangle recovery
// ---------------------------------------------------------------------------------------------

// Sides in counter-clockwise order; side k runs from corner k to corner k + 1 and the
// inward normal of side k is the direction of side k + 1.
function rectangleSides(rect is map) returns array
{
    return [{ "dir" : rect.d1, "length" : rect.length },
            { "dir" : rect.d2, "length" : rect.width },
            { "dir" : -rect.d1, "length" : rect.length },
            { "dir" : -rect.d2, "length" : rect.width }];
}

function isInsideRectangle(rect is map, point is Vector) returns boolean
{
    const local = point - rect.center;
    return abs(dot(local, rect.d1)) <= rect.length / 2 + POINT_TOLERANCE &&
        abs(dot(local, rect.d2)) <= rect.width / 2 + POINT_TOLERANCE;
}

function containsRectangle(graph is map, outer is map, inner is map) returns boolean
{
    for (var corner in inner.corners)
    {
        if (!isInsideRectangle(outer, graph.points[corner]))
            return false;
    }
    return true;
}

function sameCorners(a is array, b is array) returns boolean
{
    for (var corner in a)
    {
        if (!isIn(corner, b))
            return false;
    }
    return true;
}

// Every closed four-sided rectangle made of sketch lines.
function findRectangles(graph is map) returns array
{
    var rects = [];
    for (var c0 = 0; c0 < size(graph.points); c0 += 1)
    {
        for (var l1 in graph.links[c0])
        {
            for (var l2 in graph.links[c0])
            {
                const d1 = l1.dir;
                const d2 = l2.dir;
                if (abs(dot(d1, d2)) > PERPENDICULAR_TOLERANCE || d1[0] * d2[1] - d1[1] * d2[0] <= 0)
                    continue;
                const along1 = walkLine(graph, c0, d1);
                const along2 = walkLine(graph, c0, d2);
                for (var s1 in along1)
                {
                    const up = walkLine(graph, s1.index, d2);
                    for (var s2 in along2)
                    {
                        const c2 = stepAt(up, s2.distance);
                        if (c2 == -1)
                            continue;
                        if (stepAt(walkLine(graph, s2.index, d1), s1.distance) != c2)
                            continue;
                        const corners = [c0, s1.index, c2, s2.index];
                        var duplicate = false;
                        for (var rect in rects)
                        {
                            if (sameCorners(corners, rect.corners))
                            {
                                duplicate = true;
                                break;
                            }
                        }
                        if (!duplicate)
                        {
                            rects = append(rects, {
                                        "corners" : corners,
                                        "d1" : d1,
                                        "d2" : d2,
                                        "length" : s1.distance,
                                        "width" : s2.distance,
                                        "center" : (graph.points[c0] + graph.points[c2]) / 2
                                    });
                        }
                    }
                }
            }
        }
    }
    return rects;
}

// True when a sketch line runs clean across the rectangle and stops on both sides:
// that is two touching rectangles, not one.
function isSplit(graph is map, rect is map) returns boolean
{
    const sides = rectangleSides(rect);
    for (var k = 0; k < 4; k += 1)
    {
        const inward = sides[(k + 1) % 4].dir;
        const across = sides[(k + 1) % 4].length;
        for (var step in walkLine(graph, rect.corners[k], sides[k].dir))
        {
            if (step.distance > sides[k].length - POINT_TOLERANCE)
                break;
            if (linkAlong(graph, step.index, inward) == undefined)
                continue;
            if (linkAlong(graph, step.index, -inward) != undefined)
                continue; // the line crosses this side: an overlap, not a split
            const farEnd = stepAt(walkLine(graph, step.index, inward), across);
            if (farEnd != -1 && linkAlong(graph, farEnd, inward) == undefined)
                return true;
        }
    }
    return false;
}

// True when at some corner both lines continue past it (a crossing, not a drawn corner).
function hasCrossingCorner(graph is map, rect is map) returns boolean
{
    const sides = rectangleSides(rect);
    for (var k = 0; k < 4; k += 1)
    {
        const incoming = sides[(k + 3) % 4].dir;
        const outgoing = sides[k].dir;
        if (linkAlong(graph, rect.corners[k], -outgoing) != undefined &&
            linkAlong(graph, rect.corners[k], incoming) != undefined)
            return true;
    }
    return false;
}

// The rectangles the user drew in this sketch.
function resolveRectangles(graph is map) returns array
{
    var kept = [];
    for (var rect in findRectangles(graph))
    {
        if (!isSplit(graph, rect))
            kept = append(kept, rect);
    }
    var result = [];
    for (var i = 0; i < size(kept); i += 1)
    {
        var isOverlapPiece = false;
        if (hasCrossingCorner(graph, kept[i]))
        {
            for (var j = 0; j < size(kept); j += 1)
            {
                if (j != i && containsRectangle(graph, kept[j], kept[i]))
                {
                    isOverlapPiece = true;
                    break;
                }
            }
        }
        if (!isOverlapPiece)
            result = append(result, kept[i]);
    }
    return result;
}

// Indices of the rectangles a selected region belongs to: the smallest rectangles that
// cover it (an overlap piece belongs to every rectangle that overlaps there).
function rectanglesForRegion(context is Context, graph is map, rects is array,
        region is Query, frame is Plane) returns array
{
    const vertices = evaluateQuery(context, qAdjacent(region, AdjacencyType.VERTEX, EntityType.VERTEX));
    if (size(vertices) == 0)
        return [];
    var points = [];
    for (var vertex in vertices)
        points = append(points, toSketch2d(frame, evVertexPoint(context, { "vertex" : vertex })));

    var covering = [];
    for (var i = 0; i < size(rects); i += 1)
    {
        var inside = true;
        for (var point in points)
        {
            if (!isInsideRectangle(rects[i], point))
            {
                inside = false;
                break;
            }
        }
        if (inside)
            covering = append(covering, i);
    }

    var minimal = [];
    for (var i in covering)
    {
        var holdsAnother = false;
        for (var j in covering)
        {
            if (j != i && containsRectangle(graph, rects[i], rects[j]))
            {
                holdsAnother = true;
                break;
            }
        }
        if (!holdsAnother)
            minimal = append(minimal, i);
    }
    return minimal;
}

// ---------------------------------------------------------------------------------------------
// Geometry
// ---------------------------------------------------------------------------------------------

function referenceOffset(context is Context, reference is Query,
        center is Vector, normal is Vector) returns ValueWithUnits
{
    if (size(evaluateQuery(context, reference)) != 1)
        throw regenError("Select one offset reference.", ["reference"]);

    if (!isQueryEmpty(context, qEntityFilter(reference, EntityType.FACE)))
    {
        // Intersect the centroid's normal line with the infinite reference plane.
        const target = evPlane(context, { "face" : reference });
        const denominator = dot(normal, target.normal);
        if (abs(denominator) < 1e-10)
            throw regenError("The region normal is parallel to the reference plane; the offset is not uniquely determined.", ["reference"]);
        return dot(target.origin - center, target.normal) / denominator;
    }

    // For vertices: signed normal projection of the vertex.
    // For edges: signed normal projection of the point closest to the centroid.
    // This aligns normal coordinates; it need not put the axis on the reference.
    const measurement = evDistance(context, {
                "side0" : center,
                "side1" : reference
            });
    return dot(measurement.sides[1].point - center, normal);
}

function revolvePolygon(context is Context, id is Id, profilePlane is Plane,
        points is array)
{
    const sketchId = id + "profile";
    const sketch = newSketchOnPlane(context, sketchId, {
                "sketchPlane" : profilePlane
            });
    skPolyline(sketch, "boundary", { "points" : append(points, points[0]) });
    skSolve(sketch);
    opRevolve(context, id + "revolve", {
                "entities" : qSketchRegion(sketchId),
                "axis" : line(profilePlane.origin, profilePlane.x),
                "angleForward" : 360 * degree,
                "angleBack" : 0 * degree
            });
    opDeleteBodies(context, id + "cleanup", {
                "entities" : qCreatedBy(sketchId, EntityType.BODY)
            });
}

// Clip a cyclic polygon to either side of y = 0, reflecting the negative side.
function halfProfile(points is array, sign is number) returns array
{
    var result = [];
    for (var i = 0; i < size(points); i += 1)
    {
        const a = vector(points[i][0], sign * points[i][1]);
        const j = (i + 1) % size(points);
        const b = vector(points[j][0], sign * points[j][1]);
        const insideA = a[1] >= 0 * meter;
        const insideB = b[1] >= 0 * meter;
        if (insideA)
            result = append(result, a);
        if (insideA != insideB)
        {
            const t = -a[1] / (b[1] - a[1]);
            result = append(result, vector(a[0] + t * (b[0] - a[0]), 0 * meter));
        }
    }
    var clean = [];
    for (var point in result)
    {
        if (size(clean) == 0 || norm(point - clean[size(clean) - 1]) > POINT_TOLERANCE)
            clean = append(clean, point);
    }
    if (size(clean) > 1 && norm(clean[0] - clean[size(clean) - 1]) <= POINT_TOLERANCE)
    {
        var withoutLast = [];
        for (var i = 0; i < size(clean) - 1; i += 1)
            withoutLast = append(withoutLast, clean[i]);
        clean = withoutLast;
    }
    return clean;
}

// `corners` are the rectangle's four 3D corners in boundary order.
function buildRectangle(context is Context, id is Id, corners is array,
        center is Vector, normal is Vector, direction is Vector,
        offset is ValueWithUnits)
{
    const transverse = normalize(cross(normal, direction));
    var points = [];
    var halfLength = 0 * meter;
    var halfWidth = 0 * meter;
    for (var corner in corners)
    {
        const delta = corner - center;
        const point = vector(dot(delta, direction), dot(delta, transverse));
        points = append(points, point);
        halfLength = max(halfLength, abs(point[0]));
        halfWidth = max(halfWidth, abs(point[1]));
    }

    var aligned = true;
    for (var point in points)
        if (abs(abs(point[0]) - halfLength) > POINT_TOLERANCE ||
            abs(abs(point[1]) - halfWidth) > POINT_TOLERANCE)
            aligned = false;

    // Translate the generating profile AND its axis together. Local dimensions
    // stay identical to the zero-offset shape; the midpoint is translated.
    const profilePlane = plane(center + offset * normal, normal, direction);
    if (aligned)
    {
        revolvePolygon(context, id + "equivalent", profilePlane, [
                    vector(-halfLength, 0 * meter),
                    vector(halfLength, 0 * meter),
                    vector(halfLength, halfWidth),
                    vector(-halfLength, halfWidth)
                ]);
        return;
    }

    revolvePolygon(context, id + "positive", profilePlane, halfProfile(points, 1));
    revolvePolygon(context, id + "negative", profilePlane, halfProfile(points, -1));
    // Merge only the two contributions from THIS rectangle.
    opBoolean(context, id + "union", {
                "tools" : qUnion([
                            qCreatedBy(id + "positive" + "revolve", EntityType.BODY),
                            qCreatedBy(id + "negative" + "revolve", EntityType.BODY)]),
                "operationType" : BooleanOperationType.UNION
            });
}

// ---------------------------------------------------------------------------------------------
// Feature
// ---------------------------------------------------------------------------------------------

annotation { "Feature Type Name" : "Rectangular Revolve" }
export const rectangleLocalRevolve = defineFeature(function(context is Context,
        id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Rectangle regions (any piece of each rectangle)",
            "Filter" : EntityType.FACE && SketchObject.YES }
        definition.regions is Query;

        annotation { "Name" : "Local axis", "Default" : RectangleLocalAxis.X }
        definition.axis is RectangleLocalAxis;

        annotation { "Name" : "Touching/overlapping rectangles",
            "Default" : RectangleResultType.SEPARATE }
        definition.resultType is RectangleResultType;

        annotation { "Name" : "Position offset type",
            "Default" : RectangleOffsetType.BLIND }
        definition.offsetType is RectangleOffsetType;

        if (definition.offsetType == RectangleOffsetType.BLIND)
        {
            annotation { "Name" : "Midpoint normal offset" }
            isLength(definition.offset, ZERO_DEFAULT_LENGTH_BOUNDS);
        }
        else
        {
            annotation { "Name" : "Offset reference",
                "Filter" : EntityType.VERTEX || EntityType.EDGE ||
                    (EntityType.FACE && GeometryType.PLANE),
                "MaxNumberOfPicks" : 1 }
            definition.reference is Query;
        }
    }
    {
        const regions = evaluateQuery(context, definition.regions);
        if (size(regions) == 0)
            throw regenError("Select at least one rectangular sketch region.", ["regions"]);

        // A plane has two in-plane coordinate axes. Do not silently reinterpret Z.
        if (definition.axis == RectangleLocalAxis.Z)
            throw regenError("Local Z is the sketch normal. Choose X or Y for an in-plane revolve axis.", ["axis"]);

        // One group per sketch body: its line graph, its rectangles and which are selected.
        var groups = [];
        for (var region in regions)
        {
            const body = qOwnerBody(region);
            var g = -1;
            for (var k = 0; k < size(groups); k += 1)
            {
                if (!isQueryEmpty(context, qIntersection([groups[k].body, body])))
                {
                    g = k;
                    break;
                }
            }
            if (g == -1)
            {
                const frame = evOwnerSketchPlane(context, { "entity" : region });
                const graph = buildSegmentGraph(context, body, frame);
                const rects = resolveRectangles(graph);
                groups = append(groups, {
                            "body" : body,
                            "frame" : frame,
                            "graph" : graph,
                            "rects" : rects,
                            "use" : makeArray(size(rects), false)
                        });
                g = size(groups) - 1;
            }

            const picked = rectanglesForRegion(context, groups[g].graph, groups[g].rects,
                    region, groups[g].frame);
            if (size(picked) == 0)
                throw regenError("A selected region is not part of a rectangle.", ["regions"], region);
            for (var i in picked)
                groups[g].use[i] = true;
        }

        var count = 0;
        for (var group in groups)
        {
            const frame = group.frame;
            const normal = normalize(frame.normal);
            const localX = normalize(frame.x);
            const localY = normalize(cross(normal, localX));
            const direction = definition.axis == RectangleLocalAxis.X ? localX : localY;

            for (var i = 0; i < size(group.rects); i += 1)
            {
                if (!group.use[i])
                    continue;
                const rect = group.rects[i];
                var corners = [];
                for (var corner in rect.corners)
                    corners = append(corners, toWorld3d(frame, group.graph.points[corner]));
                const center = toWorld3d(frame, rect.center);

                var offset = 0 * meter;
                if (definition.offsetType == RectangleOffsetType.REFERENCE)
                    offset = referenceOffset(context, definition.reference, center, normal);
                else
                    offset = definition.offset;

                buildRectangle(context, id + ("rectangle" ~ count), corners,
                        center, normal, direction, offset);
                count += 1;
            }
        }

        if (definition.resultType == RectangleResultType.MERGE && count > 1)
        {
            // Union leaves rectangles that don't touch as their own bodies.
            try
            {
                opBoolean(context, id + "merge", {
                            "tools" : qCreatedBy(id, EntityType.BODY),
                            "operationType" : BooleanOperationType.UNION
                        });
            }
            catch (error)
            {
                reportFeatureWarning(context, id,
                    "Some results only touch along a line or point and could not be merged; they were kept as separate bodies.");
            }
        }
    });
