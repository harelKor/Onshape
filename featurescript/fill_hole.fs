FeatureScript 3132;
// Header/std version are rewritten by push_feature_studio to match the target Feature Studio.
import(path : "onshape/std/common.fs", version : "3132.0");

/**
 * Fill Hole: fills holes and cut pockets back in, up to the edges of the faces you pick.
 *
 * Select the inner faces of a hole or cut (cylinder, cone / countersink, drill point, slot walls,
 * any shape). Faces that touch each other are treated as one hole. For each hole:
 *  1. The selected faces are copied as a surface.
 *  2. Every open edge loop of that surface (the hole's opening, and the edge where the selected
 *     faces stop — e.g. the step of a counterbore) is capped with a fill surface.
 *  3. The closed surfaces are enclosed into a solid plug and merged into the part.
 *
 * So the fill stops at the next edge: picking only a counterbore's wall fills the counterbore and
 * leaves the through hole; picking the wall and the drill-point cone of a blind hole fills it all.
 * Caps follow the boundary edges, so openings on curved faces are closed along their real edge.
 */

annotation { "Feature Type Name" : "Fill Hole",
             "Feature Type Description" : "Fills holes and cut pockets up to the edges of the selected inner faces (cylinders, cones, any shape)." }
export const fillHole = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Hole faces",
                     "Description" : "Inner faces of the holes or cuts to fill. Touching faces fill as one hole.",
                     "Filter" : EntityType.FACE && BodyType.SOLID && ConstructionObject.NO && SketchObject.NO }
        definition.faces is Query;

        annotation { "Name" : "Merge with part", "Default" : true,
                     "Description" : "Off: each fill is made as a new part (e.g. to model a plug)" }
        definition.merge is boolean;
    }
    {
        const bodies = evaluateQuery(context, qOwnerBody(definition.faces));
        if (size(bodies) == 0)
            throw regenError("Select the inner faces of a hole or cut.", ["faces"]);

        var holeIndex = 0;
        var failed = [];
        var lastError = "";
        for (var body in bodies)
        {
            const bodyFaces = qIntersection([definition.faces, qOwnedByBody(body, EntityType.FACE)]);
            for (var holeFaces in connectedComponents(context, bodyFaces, AdjacencyType.EDGE))
            {
                const holeId = id + ("hole" ~ holeIndex);
                holeIndex += 1;
                try
                {
                    fillOneHole(context, holeId, qUnion(holeFaces), body, definition.merge);
                }
                catch (error)
                {
                    failed = append(failed, qUnion(holeFaces));
                    lastError = describeError(error);
                    const leftovers = qCreatedBy(holeId, EntityType.BODY);
                    if (!isQueryEmpty(context, leftovers))
                        opDeleteBodies(context, holeId + "cleanup", { "entities" : leftovers });
                }
            }
        }

        if (size(failed) == holeIndex)
            throw regenError("Couldn't fill the selected faces (" ~ lastError ~ "). Check they are the inside of a hole or cut.",
                ["faces"], qUnion(failed));
        if (size(failed) > 0)
        {
            setErrorEntities(context, id, { "entities" : qUnion(failed) });
            reportFeatureWarning(context, id, "Some holes couldn't be filled (shown in red): " ~ lastError);
        }
    }, { "merge" : true });

/** Copy the faces, cap every open loop, enclose into a plug and merge it with the owner body. */
function fillOneHole(context is Context, id is Id, faces is Query, body is Query, merge is boolean)
{
    const step = new box("copy faces");
    try
    {
        fillSteps(context, id, faces, body, merge, step);
    }
    catch (error)
    {
        throw step[] ~ ": " ~ describeError(error);
    }
}

function fillSteps(context is Context, id is Id, faces is Query, body is Query, merge is boolean, step is box)
{
    opExtractSurface(context, id + "extract", { "faces" : faces, "offset" : 0 * meter });

    const openEdges = qEdgeTopologyFilter(qCreatedBy(id + "extract", EntityType.EDGE), EdgeTopology.ONE_SIDED);
    const loops = connectedComponents(context, openEdges, AdjacencyType.VERTEX);
    if (size(loops) == 0)
        throw "Selected faces have no open edges";

    // Caps live under id + "cap" so qCreatedBy(id + "cap") finds them all.
    step[] = "cap openings";
    for (var i = 0; i < size(loops); i += 1)
    {
        opFillSurface(context, id + "cap" + ("loop" ~ i), {
                    "edgesG0" : qUnion(loops[i]),
                    "edgesG1" : qNothing(),
                    "edgesG2" : qNothing(),
                    "guideVertices" : qNothing()
                });
    }

    step[] = "enclose";
    opEnclose(context, id + "enclose", {
                "entities" : qUnion([qCreatedBy(id + "extract", EntityType.BODY), qCreatedBy(id + "cap", EntityType.BODY)])
            });
    const plug = qBodyType(qCreatedBy(id + "enclose", EntityType.BODY), BodyType.SOLID);
    if (isQueryEmpty(context, plug))
        throw "Enclose made no solid";

    step[] = "delete helpers";
    deleteHelpers(context, id);

    step[] = "merge";
    if (merge)
    {
        opBoolean(context, id + "merge", {
                    "tools" : qUnion([body, plug]),
                    "operationType" : BooleanOperationType.UNION
                });
    }
}

/** Remove the surface copies and caps left over from one hole. */
function deleteHelpers(context is Context, id is Id)
{
    const sheets = qBodyType(qUnion([qCreatedBy(id + "extract", EntityType.BODY), qCreatedBy(id + "cap", EntityType.BODY)]),
        BodyType.SHEET);
    if (!isQueryEmpty(context, sheets))
        opDeleteBodies(context, id + "deleteHelpers", { "entities" : sheets });
}

/** Readable text for a caught error (an op's error map or a thrown string). */
function describeError(error) returns string
{
    if (error is map && error.message != undefined)
        return toString(error.message);
    return toString(error);
}
