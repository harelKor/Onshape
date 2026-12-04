FeatureScript 3132;
// Header/std version are rewritten by push_feature_studio to match the target Feature Studio.
import(path : "onshape/std/common.fs", version : "3132.0");

/**
 * Clearance Cut: cuts the shape of selected faces out of other parts, with a clearance offset,
 * so the part (servo, horn, bearing, motor boss...) doesn't interfere.
 *
 * Selected faces are split into groups of touching faces; each group is cut as its own shape:
 *  - A flat face (or touching faces in one plane), e.g. a servo's top face: its outline, cut along
 *    its outward normal, starting at the face.
 *  - A ring of side walls, e.g. a horn's round face plus the flat faces that close it: the shape
 *    the ring encloses, cut along the ring's axis, starting at its free end (the end that sticks
 *    out of the part).
 * For each group:
 *  1. An exact solid copy of the shape is made (flat: a thin extrude of the face; ring: the faces
 *     copied, both open ends capped with fill surfaces, enclosed).
 *  2. The side walls are pushed out by the offset (the clearance all around).
 *  3. The ends are pushed out like a normal extrude: direction 1 (away from the part; flip to
 *     reverse) with Blind (depth past the face), Up to vertex / face or Through all, and optionally
 *     a second direction for the other end. An end with no direction only gets the offset.
 * All tools are then subtracted from the parts to cut. The selected part is never changed.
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
/** Thickness of the seed solid made from a flat face; the cut ends account for it. */
const SEED_THICKNESS = 0.1 * millimeter;
/** |normal . axis| above this marks a face of the tool as an end cap rather than a side wall. */
const CAP_NORMAL_DOT = 0.7;

annotation { "Feature Type Name" : "Clearance Cut",
             "Feature Type Description" : "Cuts the shape of selected faces (flat faces or rings of side walls) out of other parts, with a clearance offset." }
export const clearanceCut = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Outline faces",
                     "Description" : "Flat faces to cut along their normal, and/or side faces that go around a shape (e.g. a horn's round face and flat sides). Touching faces are one shape.",
                     "Filter" : EntityType.FACE && ConstructionObject.NO && SketchObject.NO }
        definition.faces is Query;

        annotation { "Name" : "Parts to cut", "Filter" : EntityType.BODY && BodyType.SOLID }
        definition.targets is Query;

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
            throw regenError("Select the faces to cut.", ["faces"]);
        if (isQueryEmpty(context, definition.targets))
            throw regenError("Select the parts to cut.", ["targets"]);
        if (definition.endType == ClearanceCutEnd.UP_TO && isQueryEmpty(context, definition.endEntity))
            throw regenError("Select a vertex or face to cut up to.", ["endEntity"]);
        if (definition.hasSecondDirection && definition.secondEndType == ClearanceCutEnd.UP_TO &&
            isQueryEmpty(context, definition.secondEndEntity))
            throw regenError("Select a vertex or face to cut up to.", ["secondEndEntity"]);

        var tools = [];
        var failed = [];
        var lastError = "";
        var shapeIndex = 0;
        for (var body in evaluateQuery(context, qOwnerBody(definition.faces)))
        {
            const bodyFaces = qIntersection([definition.faces, qOwnedByBody(body, EntityType.FACE)]);
            for (var group in connectedComponents(context, bodyFaces, AdjacencyType.EDGE))
            {
                // Try the touching faces as one shape; if that fails (e.g. a flat top face touching
                // a round boss), cut flat faces and the other faces as separate shapes.
                var attempts = [[qUnion(group)]];
                if (size(group) > 1)
                    attempts = append(attempts, splitFlatFaces(context, qUnion(group)));
                for (var a = 0; a < size(attempts); a += 1)
                {
                    const attempt = attempts[a];
                    var made = [];
                    var bad = [];
                    for (var shapeFaces in attempt)
                    {
                        const shapeId = id + ("shape" ~ shapeIndex);
                        shapeIndex += 1;
                        const step = new box("copy faces");
                        try
                        {
                            made = append(made, makeTool(context, shapeId, shapeFaces, body, definition, step));
                        }
                        catch (error)
                        {
                            bad = append(bad, shapeFaces);
                            lastError = "'" ~ step[] ~ "': " ~ describeError(error);
                            const leftovers = qCreatedBy(shapeId, EntityType.BODY);
                            if (!isQueryEmpty(context, leftovers))
                                opDeleteBodies(context, shapeId + "cleanup", { "entities" : leftovers });
                        }
                    }
                    if (size(bad) == 0 || a == size(attempts) - 1)
                    {
                        tools = concatenateArrays([tools, made]);
                        failed = concatenateArrays([failed, bad]);
                        break;
                    }
                    if (size(made) > 0)
                        opDeleteBodies(context, id + ("discard" ~ shapeIndex), { "entities" : qUnion(made) });
                }
            }
        }

        if (size(tools) == 0)
            throw regenError("Clearance Cut failed at " ~ lastError ~
                    ". Pick flat faces, or side faces that go all around a shape.", ["faces"], definition.faces);

        opBoolean(context, id + "cut", {
                    "tools" : qUnion(tools),
                    "targets" : definition.targets,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });

        if (size(failed) > 0)
        {
            setErrorEntities(context, id, { "entities" : qUnion(failed) });
            reportFeatureWarning(context, id, "Some faces couldn't be cut (shown in red): failed at " ~ lastError);
        }
    }, { "offset" : 0.3 * millimeter, "endType" : ClearanceCutEnd.THROUGH_ALL, "flip" : false, "depth" : 10 * millimeter,
         "endEntity" : qNothing(), "hasSecondDirection" : false, "secondEndType" : ClearanceCutEnd.BLIND,
         "secondDepth" : 10 * millimeter, "secondEndEntity" : qNothing() });

/**
 * Build the clearance tool for one group of touching faces and return it.
 * axis points in direction 1 (away from the part, or reversed when flipped).
 */
function makeTool(context is Context, id is Id, faces is Query, owner is Query, definition is map, step is box) returns Query
{
    // 1. Exact solid copy of the shape, and the direction pointing away from the part.
    var tool;
    var outward;
    var seedSign = 0; // the cap that sits SEED_THICKNESS past the face (flat faces only)
    const flatNormal = commonPlaneNormal(context, faces);
    if (flatNormal != undefined)
    {
        step[] = "extrude flat face";
        opExtrude(context, id + "seed", {
                    "entities" : faces,
                    "direction" : flatNormal,
                    "endBound" : BoundingType.BLIND,
                    "endDepth" : SEED_THICKNESS
                });
        tool = qCreatedBy(id + "seed", EntityType.BODY);
        outward = flatNormal;
        seedSign = 1;
    }
    else
    {
        const ring = encloseRing(context, id, faces, step);
        tool = ring.tool;
        step[] = "find free end";
        outward = freeEndDirection(context, tool, ring.axis, owner);
    }
    const axis = definition.flip ? -outward : outward;
    if (definition.flip)
        seedSign = -seedSign;

    // 2. Clearance on the side walls.
    step[] = "offset sides";
    if (definition.offset > TOLERANCE.zeroLength * meter)
    {
        const sides = facesOfTool(context, tool, axis, 0);
        if (size(sides) > 0)
        {
            opOffsetFace(context, id + "offsetSides", {
                        "moveFaces" : qUnion(sides),
                        "offsetDistance" : definition.offset
                    });
        }
    }

    // 3. Push each end out (sign 1: direction 1 end, -1: the other end).
    for (var sign in [1, -1])
    {
        var end = { "kind" : undefined };
        if (sign == 1)
        {
            step[] = "extend first direction";
            end = { "kind" : definition.endType, "depth" : definition.depth, "entity" : definition.endEntity };
        }
        else
        {
            step[] = "extend second direction";
            if (definition.hasSecondDirection)
                end = { "kind" : definition.secondEndType, "depth" : definition.secondDepth, "entity" : definition.secondEndEntity };
        }

        const caps = facesOfTool(context, tool, axis, sign);
        if (size(caps) == 0)
            continue;
        var distance = endDistance(context, end, caps[0], definition.targets, definition.offset);
        if (sign == seedSign)
            distance -= SEED_THICKNESS; // depths count from the face, not from the seed's far side
        if (abs(distance) > TOLERANCE.zeroLength * meter)
        {
            opOffsetFace(context, id + ("extendEnd" ~ (sign > 0 ? "A" : "B")), {
                        "moveFaces" : qUnion(caps),
                        "offsetDistance" : distance
                    });
        }
    }
    return tool;
}

/** Split faces into touching groups of flat faces in one plane, and touching groups of the rest. */
function splitFlatFaces(context is Context, faces is Query) returns array
{
    var planes = [];  // [{ "normal", "faces" }] for flat faces
    var others = [];
    for (var face in evaluateQuery(context, faces))
    {
        const normal = commonPlaneNormal(context, face);
        if (normal == undefined)
        {
            others = append(others, face);
            continue;
        }
        var placed = false;
        for (var i = 0; i < size(planes); i += 1)
        {
            if (commonPlaneNormal(context, qUnion([planes[i][0], face])) != undefined)
            {
                planes[i] = append(planes[i], face);
                placed = true;
                break;
            }
        }
        if (!placed)
            planes = append(planes, [face]);
    }
    var result = [];
    for (var sameplane in planes)
    {
        for (var piece in connectedComponents(context, qUnion(sameplane), AdjacencyType.EDGE))
            result = append(result, qUnion(piece));
    }
    if (size(others) > 0)
    {
        for (var piece in connectedComponents(context, qUnion(others), AdjacencyType.EDGE))
            result = append(result, qUnion(piece));
    }
    return result;
}

/** Outward normal shared by all the faces if they are flat and in one plane, otherwise undefined. */
function commonPlaneNormal(context is Context, faces is Query)
{
    var normal = undefined;
    var origin = undefined;
    for (var face in evaluateQuery(context, faces))
    {
        var facePlane;
        try silent
        {
            facePlane = evPlane(context, { "face" : face });
        }
        if (facePlane == undefined)
            return undefined;
        if (normal == undefined)
        {
            normal = facePlane.normal;
            origin = facePlane.origin;
        }
        else if (dot(normal, facePlane.normal) < 1 - TOLERANCE.zeroAngle ||
            abs(dot(facePlane.origin - origin, normal)) > TOLERANCE.zeroLength * meter)
            return undefined;
    }
    return normal;
}

/** Copy a ring of side faces, cap its open ends and enclose it into a solid. */
function encloseRing(context is Context, id is Id, faces is Query, step is box) returns map
{
    step[] = "copy faces";
    opExtractSurface(context, id + "extract", { "faces" : faces, "offset" : 0 * meter });

    const openEdges = qEdgeTopologyFilter(qCreatedBy(id + "extract", EntityType.EDGE), EdgeTopology.ONE_SIDED);
    const loops = connectedComponents(context, openEdges, AdjacencyType.VERTEX);
    if (size(loops) == 0)
        throw "the faces have no open ends";

    step[] = "cap ends";
    for (var i = 0; i < size(loops); i += 1)
    {
        opFillSurface(context, id + "cap" + ("loop" ~ i), {
                    "edgesG0" : qUnion(loops[i]),
                    "edgesG1" : qNothing(),
                    "edgesG2" : qNothing(),
                    "guideVertices" : qNothing()
                });
    }
    const axis = faceNormal(context, qNthElement(qCreatedBy(id + "cap", EntityType.FACE), 0));

    step[] = "enclose";
    opEnclose(context, id + "enclose", {
                "entities" : qUnion([qCreatedBy(id + "extract", EntityType.BODY), qCreatedBy(id + "cap", EntityType.BODY)])
            });
    const tool = qBodyType(qCreatedBy(id + "enclose", EntityType.BODY), BodyType.SOLID);
    if (isQueryEmpty(context, tool))
        throw "enclose made no solid - the faces don't go all the way around";

    step[] = "delete helpers";
    const sheets = qBodyType(qUnion([qCreatedBy(id + "extract", EntityType.BODY), qCreatedBy(id + "cap", EntityType.BODY)]),
        BodyType.SHEET);
    if (!isQueryEmpty(context, sheets))
        opDeleteBodies(context, id + "deleteHelpers", { "entities" : sheets });
    return { "tool" : tool, "axis" : axis };
}

/**
 * Axis direction of a ring's free end: of its two end caps, the one the owner part extends
 * least beyond (e.g. the tip of a horn boss rather than the end inside the servo case).
 */
function freeEndDirection(context is Context, tool is Query, axis is Vector, owner is Query) returns Vector
{
    var best = undefined;
    var bestReach = undefined;
    for (var sign in [1, -1])
    {
        const caps = facesOfTool(context, tool, axis, sign);
        if (size(caps) == 0)
            continue;
        const capPlane = evFaceTangentPlane(context, { "face" : caps[0], "parameter" : vector(0.5, 0.5) });
        const frame = coordSystem(capPlane.origin, perpendicularVector(capPlane.normal), capPlane.normal);
        const reach = evBox3d(context, { "topology" : owner, "cSys" : frame, "tight" : true }).maxCorner[2];
        if (bestReach == undefined || reach < bestReach)
        {
            best = sign * axis;
            bestReach = reach;
        }
    }
    if (best == undefined)
        throw "couldn't find the ends of the shape";
    return best;
}

/**
 * How far to push one end cap out along its outward normal.
 * end.kind undefined (no direction on this side) gives just the clearance offset.
 */
function endDistance(context is Context, end is map, cap is Query, targets is Query, offset is ValueWithUnits) returns ValueWithUnits
{
    if (end.kind == undefined)
        return offset;
    if (end.kind == ClearanceCutEnd.BLIND)
        return end.depth;

    const capPlane = evFaceTangentPlane(context, { "face" : cap, "parameter" : vector(0.5, 0.5) });
    const frame = coordSystem(capPlane.origin, perpendicularVector(capPlane.normal), capPlane.normal);
    if (end.kind == ClearanceCutEnd.THROUGH_ALL)
    {
        const reach = evBox3d(context, { "topology" : targets, "cSys" : frame, "tight" : true }).maxCorner[2];
        return max(offset, reach + THROUGH_MARGIN);
    }
    return distanceToEntity(context, end.entity, capPlane.origin, capPlane.normal);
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

/**
 * Faces of the tool solid, sorted by their outward normal against the axis:
 * sign 0 = side walls, 1 = end caps facing +axis, -1 = end caps facing -axis.
 */
function facesOfTool(context is Context, tool is Query, axis is Vector, sign is number) returns array
{
    var result = [];
    for (var face in evaluateQuery(context, qOwnedByBody(tool, EntityType.FACE)))
    {
        const along = dot(faceNormal(context, face), axis);
        const isCap = abs(along) > CAP_NORMAL_DOT;
        if ((sign == 0 && !isCap) || (sign != 0 && isCap && along * sign > 0))
            result = append(result, face);
    }
    return result;
}

/** Normal at the middle of a face's parameter range. */
function faceNormal(context is Context, face is Query) returns Vector
{
    return evFaceTangentPlane(context, { "face" : face, "parameter" : vector(0.5, 0.5) }).normal;
}

/** Readable text for a caught error (an op's error map or a thrown string). */
function describeError(error) returns string
{
    if (error is map && error.message != undefined)
        return toString(error.message);
    return toString(error);
}
