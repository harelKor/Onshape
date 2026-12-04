FeatureScript 3132;
// Header/std version are rewritten by push_feature_studio to match the target Feature Studio.
import(path : "onshape/std/common.fs", version : "3132.0");

/**
 * Clearance Cut: cuts the shape outlined by selected side faces out of other parts, with a
 * clearance offset, so the part (servo horn, bearing, motor boss...) doesn't interfere.
 *
 * Select the side walls that go around the shape — e.g. a servo horn's half-round face and the
 * flat faces that close it. Together they must form a closed ring. Then:
 *  1. The faces are copied as a surface; each open end of the ring is capped with a fill surface
 *     and the copy is enclosed into a solid with exactly that shape.
 *  2. The side walls are pushed out by the offset (the clearance all around).
 *  3. The ends are pushed out like a normal extrude: one direction (flip to choose which end) with
 *     an end type — Blind (depth past the end of the faces), Up to vertex / face, or Through all —
 *     and optionally a second direction for the other end. An end with no direction set only gets
 *     the clearance offset.
 *  4. That tool is subtracted from the parts to cut. The selected part is never changed.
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

annotation { "Feature Type Name" : "Clearance Cut",
             "Feature Type Description" : "Cuts the shape outlined by selected side faces out of other parts, with a clearance offset." }
export const clearanceCut = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Outline faces",
                     "Description" : "Side faces that go all around the shape (e.g. a servo horn's round face and flat sides).",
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
            throw regenError("Select the side faces that go around the shape.", ["faces"]);
        if (isQueryEmpty(context, definition.targets))
            throw regenError("Select the parts to cut.", ["targets"]);
        if (definition.endType == ClearanceCutEnd.UP_TO && isQueryEmpty(context, definition.endEntity))
            throw regenError("Select a vertex or face to cut up to.", ["endEntity"]);
        if (definition.hasSecondDirection && definition.secondEndType == ClearanceCutEnd.UP_TO &&
            isQueryEmpty(context, definition.secondEndEntity))
            throw regenError("Select a vertex or face to cut up to.", ["secondEndEntity"]);

        const step = new box("copy faces");
        try
        {
            cutSteps(context, id, definition, step);
        }
        catch (error)
        {
            throw regenError("Clearance Cut failed at '" ~ step[] ~ "': " ~ describeError(error) ~
                    ". Check the faces form a closed ring around the shape.", ["faces"], definition.faces);
        }
    }, { "offset" : 0.3 * millimeter, "endType" : ClearanceCutEnd.THROUGH_ALL, "flip" : false, "depth" : 10 * millimeter,
         "endEntity" : qNothing(), "hasSecondDirection" : false, "secondEndType" : ClearanceCutEnd.BLIND,
         "secondDepth" : 10 * millimeter, "secondEndEntity" : qNothing() });

function cutSteps(context is Context, id is Id, definition is map, step is box)
{
    // 1. Exact copy of the shape as a solid.
    opExtractSurface(context, id + "extract", { "faces" : definition.faces, "offset" : 0 * meter });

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
        throw "enclose made no solid";

    step[] = "delete helpers";
    const sheets = qBodyType(qUnion([qCreatedBy(id + "extract", EntityType.BODY), qCreatedBy(id + "cap", EntityType.BODY)]),
        BodyType.SHEET);
    if (!isQueryEmpty(context, sheets))
        opDeleteBodies(context, id + "deleteHelpers", { "entities" : sheets });

    // 2. Clearance on the side walls.
    step[] = "offset sides";
    if (definition.offset > TOLERANCE.zeroLength * meter)
    {
        opOffsetFace(context, id + "offsetSides", {
                    "moveFaces" : qUnion(facesOfTool(context, tool, axis, 0)),
                    "offsetDistance" : definition.offset
                });
    }

    // 3. Push each end out (sign 1: ends facing +axis, -1: ends facing -axis).
    //    Direction 1 is the +axis end, or the -axis end when flipped.
    const firstSign = definition.flip ? -1 : 1;
    for (var sign in [1, -1])
    {
        var end = { "type" : undefined };
        if (sign == firstSign)
        {
            step[] = "extend first direction";
            end = { "type" : definition.endType, "depth" : definition.depth, "entity" : definition.endEntity };
        }
        else
        {
            step[] = "extend second direction";
            if (definition.hasSecondDirection)
                end = { "type" : definition.secondEndType, "depth" : definition.secondDepth, "entity" : definition.secondEndEntity };
        }

        const caps = facesOfTool(context, tool, axis, sign);
        if (size(caps) == 0)
            continue;
        const distance = endDistance(context, end, caps[0], definition.targets, definition.offset);
        if (abs(distance) > TOLERANCE.zeroLength * meter)
        {
            opOffsetFace(context, id + ("extendEnd" ~ (sign > 0 ? "A" : "B")), {
                        "moveFaces" : qUnion(caps),
                        "offsetDistance" : distance
                    });
        }
    }

    // 4. Cut.
    step[] = "cut";
    opBoolean(context, id + "cut", {
                "tools" : tool,
                "targets" : definition.targets,
                "operationType" : BooleanOperationType.SUBTRACTION
            });
}

/**
 * How far to push one end cap out along its outward normal.
 * end.type undefined (no direction on this side) gives just the clearance offset.
 */
function endDistance(context is Context, end is map, cap is Query, targets is Query, offset is ValueWithUnits) returns ValueWithUnits
{
    if (end.type == undefined)
        return offset;
    if (end.type == ClearanceCutEnd.BLIND)
        return end.depth;

    const capPlane = evFaceTangentPlane(context, { "face" : cap, "parameter" : vector(0.5, 0.5) });
    const frame = coordSystem(capPlane.origin, perpendicularVector(capPlane.normal), capPlane.normal);
    if (end.type == ClearanceCutEnd.THROUGH_ALL)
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
