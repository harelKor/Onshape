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
 *  3. The two ends are pushed out: through the whole target ("Through all"), or just by the offset
 *     plus "Extend ends" ("Selected faces only").
 *  4. That tool is subtracted from the parts to cut. The selected part is never changed.
 */

export enum ClearanceCutExtent
{
    annotation { "Name" : "Through all" }
    THROUGH_ALL,
    annotation { "Name" : "Selected faces only" }
    FACES
}

const OFFSET_BOUNDS = { (meter) : [0, 0.0003, 0.05], (millimeter) : 0.3, (inch) : 0.012 } as LengthBoundSpec;
const EXTEND_BOUNDS = { (meter) : [0, 0, 1], (millimeter) : 0, (inch) : 0 } as LengthBoundSpec;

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

        annotation { "Name" : "Extent" }
        definition.extent is ClearanceCutExtent;

        if (definition.extent == ClearanceCutExtent.FACES)
        {
            annotation { "Name" : "Extend ends", "Description" : "Extra cut depth past both ends of the faces" }
            isLength(definition.extend, EXTEND_BOUNDS);
        }
    }
    {
        if (isQueryEmpty(context, definition.faces))
            throw regenError("Select the side faces that go around the shape.", ["faces"]);
        if (isQueryEmpty(context, definition.targets))
            throw regenError("Select the parts to cut.", ["targets"]);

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
    }, { "offset" : 0.3 * millimeter, "extent" : ClearanceCutExtent.THROUGH_ALL, "extend" : 0 * meter });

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
    step[] = "extend ends";
    for (var sign in [1, -1])
    {
        const caps = facesOfTool(context, tool, axis, sign);
        if (size(caps) == 0)
            continue;
        const capNormal = faceNormal(context, caps[0]);
        var distance = definition.offset;
        if (definition.extent == ClearanceCutExtent.FACES)
        {
            distance += definition.extend;
        }
        else
        {
            const capPoint = evFaceTangentPlane(context, { "face" : caps[0], "parameter" : vector(0.5, 0.5) }).origin;
            const frame = coordSystem(capPoint, perpendicularVector(capNormal), capNormal);
            const reach = evBox3d(context, { "topology" : definition.targets, "cSys" : frame, "tight" : true }).maxCorner[2];
            distance = max(distance, reach + THROUGH_MARGIN);
        }
        if (distance > TOLERANCE.zeroLength * meter)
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
