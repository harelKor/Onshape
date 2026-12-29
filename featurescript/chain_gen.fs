FeatureScript 3044;
import(path : "onshape/std/geometry.fs", version : "3044.0");

/**
 * ORBIT CHAIN GEN: #25 / #35 roller chain around sprockets and idlers.
 *
 * Based on the chain half of "Belt & Chain Gen" by Jonathan Mi & Andrew Card
 * (https://cad.onshape.com/documents/53c0b14cad92676c14e04e97), itself derived from Joshua Wang's
 * Configurable Parts Featurescripts
 * (https://cad.onshape.com/documents/b273b67c06b86b78b01b6f3a). Differences from the original:
 *   - links are modelled here instead of being imported from the original's "Links" part studio
 *   - the chain takes the nearest EVEN number of links, unless "Allow half link" is on
 *   - the info box and the feature name say how far the chain is from its path
 *   - guides work in either direction, and guides the chain can't reach are an error
 *
 * How the path works: every guide has a signed radius, + when the chain runs around it (inside the
 * loop) and - when it presses on the chain from outside. Going clockwise, the straight run between
 * two guides touches both at the same direction "normal", which points out of the loop.
 */

export enum ChainPitch
{
    annotation { "Name" : "#25 (0.25in)" }
    A25,
    annotation { "Name" : "#35 (0.375in)" }
    A35
}

/**
 * Chain sizes. `height` is the link plate height, `width` the overall width over the pins,
 * `linkMass` the mass of one pitch (height, width and mass are the original feature's values).
 */
const CHAIN_DIMS = {
        ChainPitch.A25 : {
            "name" : "#25",
            "pitch" : 0.25 * inch,
            "height" : 0.237 * inch,
            "width" : 0.359 * inch,
            "linkMass" : 0.83 * gram,
            "rollerDiameter" : 0.13 * inch,
            "rollerWidth" : 0.125 * inch,
            "pinDiameter" : 0.0905 * inch,
            "plateThickness" : 0.03 * inch },
        ChainPitch.A35 : {
            "name" : "#35",
            "pitch" : 0.375 * inch,
            "height" : 0.356 * inch,
            "width" : 0.472 * inch,
            "linkMass" : 3.33 * gram,
            "rollerDiameter" : 0.2 * inch,
            "rollerWidth" : 0.1875 * inch,
            "pinDiameter" : 0.141 * inch,
            "plateThickness" : 0.05 * inch }
    };

/** The feature name starts with WARNING when the chain is off its path by more than this (as in Belt Gen). */
const ROUNDING_WARNING_LENGTH = 0.05 * millimeter;

/** Turns smaller than this count as the chain running straight past a guide. */
const STRAIGHT_TOLERANCE = 0.0001 * degree;

const FULL_TURN = 2 * PI * radian;

annotation { "Feature Type Name" : "OrbitChainGen", "Feature Name Template" : "#_name",
        "Feature Type Description" : "Creates a #25 or #35 roller chain around sprockets and idlers. Based on Belt & Chain Gen by Jonathan Mi & Andrew Card, derived from Joshua Wang's Configurable Parts Featurescripts." }
export const chainGen = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Pitch", "UIHint" : [UIHint.SHOW_LABEL, UIHint.REMEMBER_PREVIOUS_VALUE] }
        definition.chainPitch is ChainPitch;

        annotation { "Name" : "Generate Links", "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE],
                    "Description" : "On: every link is modelled. Off: one solid band the size of the chain, much faster." }
        definition.links is boolean;

        annotation { "Name" : "Allow half link", "Default" : false,
                    "Description" : "Off: the chain always has an even number of links. On: an odd number is allowed, closed with one half (offset) link." }
        definition.halfLink is boolean;

        annotation { "Name" : "Reference Plane", "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1,
                    "Description" : "The middle of the chain's width." }
        definition.refPlane is Query;

        annotation { "Name" : "Guides (in order around the chain)", "Item name" : "Guide", "Driven query" : "c", "Item label template" : "#c" }
        definition.guides is array;
        for (var guide in definition.guides)
        {
            annotation { "Name" : "Circle", "Filter" : GeometryType.CIRCLE && SketchObject.YES, "MaxNumberOfPicks" : 1,
                        "Description" : "A sprocket's pitch circle, or the outside of a round idler." }
            guide.c is Query;

            annotation { "Name" : "Inside / Outside", "Default" : true }
            guide.i is boolean;

            annotation { "Name" : "Toothed / Round", "Default" : true }
            guide.t is boolean;
        }

        annotation { "Name" : "Mate Connectors", "Default" : false, "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE] }
        definition.m is boolean;
    }
    {
        const dims = CHAIN_DIMS[definition.chainPitch];

        if (isQueryEmpty(context, definition.refPlane))
        {
            throw regenError("Select a mate connector as the reference plane.", ["refPlane"]);
        }
        const p = evPlane(context, { "face" : definition.refPlane });

        const guides = readGuides(context, p, definition.guides, dims);
        const route = chainRoute(guides, dims.pitch);

        const linkCount = chainLinkCount(route.length, dims.pitch, definition.halfLink);
        const chainLength = linkCount * dims.pitch;

        // Two sprockets: the center distance at which this chain fits exactly.
        var center;
        var fittingCenter;
        if (size(guides) == 2)
        {
            center = norm(guides[1].center - guides[0].center);
            fittingCenter = twoSprocketCenter(guides[0].radius, guides[1].radius, dims.pitch, chainLength, center);
        }

        reportFeatureInfo(context, id, chainRoundingInfo(route.length, linkCount, dims.pitch, center, fittingCenter));

        var chain;
        if (definition.links)
        {
            chain = buildLinks(context, id + "links", p, route, linkCount, dims);
        }
        else
        {
            chain = buildBand(context, id + "band", p, route, dims);
        }

        setProperty(context, { "entities" : chain, "propertyType" : PropertyType.NAME, "value" : linkCount ~ "L " ~ dims.name ~ " Chain" });
        setProperty(context, { "entities" : chain, "propertyType" : PropertyType.MATERIAL,
                    "value" : material("Steel", 7.8 * gram / centimeter ^ 3) });
        setProperty(context, { "entities" : chain, "propertyType" : PropertyType.MASS_OVERRIDE, "value" : linkCount * dims.linkMass });

        // A feature name shows one '#' for each '##'.
        var featureName = linkCount ~ "L #" ~ dims.name ~ " Chain - " ~ mmText(route.length, 2) ~ "mm";
        if (abs(chainLength - route.length) > ROUNDING_WARNING_LENGTH)
        {
            featureName = "WARNING " ~ featureName ~ " path, chain " ~ signedMmText(chainLength - route.length, 2) ~ "mm";
            if (fittingCenter != undefined)
            {
                featureName = featureName ~ ", CD " ~ mmText(fittingCenter, 2) ~ "mm (" ~ signedMmText(fittingCenter - center, 2) ~ "mm)";
            }
        }
        setFeatureComputedParameter(context, id, { "name" : "_name", "value" : featureName });

        if (definition.m)
        {
            for (var i = 0; i < size(guides); i += 1)
            {
                const circleSystem = guides[i].coordSystem;
                opMateConnector(context, id + ("mate" ~ i), {
                            "coordSystem" : coordSystem(project(p, circleSystem.origin), circleSystem.xAxis, circleSystem.zAxis),
                            "owner" : chain });
            }
        }
    });

/**
 * The picked guides as { center (2D in p), radius (of the chain's pin line), side (+1 inside the
 * loop, -1 outside), coordSystem }, in the picked order.
 */
function readGuides(context is Context, p is Plane, picked is array, dims is map) returns array
{
    var guides = [];
    var insideCount = 0;
    var firstPlane;
    for (var guide in picked)
    {
        if (isQueryEmpty(context, guide.c))
        {
            throw regenError("Every guide needs a circle.", ["guides"]);
        }
        const sketchPlane = evOwnerSketchPlane(context, { "entity" : guide.c });
        if (firstPlane == undefined)
        {
            firstPlane = sketchPlane;
        }
        if (!coplanarPlanes(firstPlane, sketchPlane))
        {
            throw regenError("All guides must be coplanar.", ["guides"], guide.c);
        }

        const circle = evCurveDefinition(context, { "edge" : guide.c });
        // On a round idler the link plates' edges ride on the circle, so the pins run half a plate further out.
        const radius = circle.radius + (guide.t ? 0 * meter : dims.height / 2);
        if (radius <= max(dims.pitch, dims.height) / 2)
        {
            throw regenError("This circle is too small for the chain to bend around.", ["guides"], guide.c);
        }
        guides = append(guides, {
                    "center" : worldToPlane(p, circle.coordSystem.origin),
                    "radius" : radius,
                    "side" : guide.i ? 1 : -1,
                    "coordSystem" : circle.coordSystem });
        insideCount += guide.i ? 1 : 0;
    }
    if (insideCount < 2)
    {
        throw regenError("There must be at least two inside guides.", ["guides"]);
    }
    if (!parallelVectors(p.normal, firstPlane.normal))
    {
        throw regenError("Reference plane must be parallel with the guides' sketch.", ["refPlane", "guides"]);
    }
    return guides;
}

/**
 * The chain's pin line around the guides, clockwise in the plane, as { length, segments }.
 * Guides picked counter-clockwise are reversed.
 */
function chainRoute(guides is array, pitch is ValueWithUnits) returns map
{
    var route = clockwiseRoute(guides, pitch);
    if (!route.closesOnce)
    {
        route = clockwiseRoute(reverse(guides), pitch);
    }
    if (!route.closesOnce)
    {
        throw regenError("The chain can't touch every guide in this order. Check the guides' order and Inside / Outside.", ["guides"]);
    }
    return route;
}

/**
 * The route when the guides are taken clockwise. `closesOnce` is true when the turns at the guides
 * add up to one full turn, which is what a chain that touches every guide does.
 *
 * Segments run in order, each with its `start` along the chain and its `length` measured in chain,
 * not in arc: a link is a straight chord, so a wrap takes slightly less chain than its arc.
 */
function clockwiseRoute(guides is array, pitch is ValueWithUnits) returns map
{
    const n = size(guides);

    // Direction (out of the loop) in which the straight run after each guide touches it.
    var normals = [];
    for (var i = 0; i < n; i += 1)
    {
        const guide = guides[i];
        const next = guides[(i + 1) % n];
        const between = next.center - guide.center;
        const ratio = (guide.side * guide.radius - next.side * next.radius) / max(norm(between), 1e-6 * meter);
        if (abs(ratio) >= 1)
        {
            throw regenError("Two guides next to each other are too close together for the chain to pass.", ["guides"]);
        }
        normals = append(normals, atan2(between[1], between[0]) + acos(ratio));
    }

    var segments = [];
    var length = 0 * meter;
    var turned = 0 * radian;
    for (var i = 0; i < n; i += 1)
    {
        const guide = guides[i];
        const next = guides[(i + 1) % n];
        const normal = normals[i];

        const from = guide.center + guide.side * guide.radius * unitVector(normal);
        const to = next.center + next.side * next.radius * unitVector(normal);
        segments = append(segments, { "isArc" : false, "start" : length, "length" : norm(to - from),
                    "from" : from, "to" : to, "normal" : normal });
        length += norm(to - from);

        // Clockwise around an inside guide, counter-clockwise around an outside one.
        const sweep = turnAngle(next.side * (normal - normals[(i + 1) % n]));
        turned += next.side * sweep;
        if (sweep > 0 * radian)
        {
            const chainRadius = pitch * radian / (2 * asin(pitch / (2 * next.radius)));
            const wrap = chainRadius * sweep / radian;
            segments = append(segments, { "isArc" : true, "start" : length, "length" : wrap,
                        "center" : next.center, "radius" : next.radius, "side" : next.side,
                        "normal" : normal, "sweep" : sweep });
            length += wrap;
        }
    }

    return { "length" : length, "segments" : segments, "closesOnce" : abs(turned - FULL_TURN) < 0.01 * degree };
}

/** An angle brought into [0, one turn), with anything a rounding error below a full turn taken as 0. */
function turnAngle(angle is ValueWithUnits) returns ValueWithUnits
{
    const turn = angle - FULL_TURN * floor(angle / FULL_TURN);
    return (turn < STRAIGHT_TOLERANCE || turn > FULL_TURN - STRAIGHT_TOLERANCE) ? 0 * radian : turn;
}

/** 2D unit vector at an angle from the plane's x axis. */
function unitVector(angle is ValueWithUnits) returns Vector
{
    return vector(cos(angle), sin(angle));
}

/** 2D point on an arc segment, `turn` after its start, `offset` to the outside of the loop. */
function arcPoint(segment is map, turn is ValueWithUnits, offset is ValueWithUnits) returns Vector
{
    return segment.center + (segment.side * segment.radius + offset) * unitVector(segment.normal - segment.side * turn);
}

/** 2D point on the pin line, `along` from the route's start. */
function routePoint(route is map, along is ValueWithUnits) returns Vector
{
    var segment = route.segments[0];
    for (var candidate in route.segments)
    {
        if (along >= candidate.start)
        {
            segment = candidate;
        }
    }
    const fraction = (along - segment.start) / segment.length;
    if (segment.isArc)
    {
        return arcPoint(segment, fraction * segment.sweep, 0 * meter);
    }
    return segment.from + fraction * (segment.to - segment.from);
}

/** Number of links for a path: the nearest even number, or the nearest number when a half link is allowed. */
function chainLinkCount(pathLength is ValueWithUnits, pitch is ValueWithUnits, allowHalfLink is boolean) returns number
{
    const links = pathLength / pitch;
    return allowHalfLink ? round(links) : 2 * round(links / 2);
}

/** Builds the chain as one solid band the size of the links. Returns its body. */
function buildBand(context is Context, id is Id, p is Plane, route is map, dims is map) returns Query
{
    const sketch = newSketchOnPlane(context, id + "sketch", { "sketchPlane" : p });
    for (var side in [-1, 1])
    {
        const offset = side * dims.height / 2;
        const name = side == 1 ? "outer" : "inner";
        for (var i = 0; i < size(route.segments); i += 1)
        {
            const segment = route.segments[i];
            if (segment.isArc)
            {
                skArc(sketch, name ~ i, {
                            "start" : arcPoint(segment, 0 * radian, offset),
                            "mid" : arcPoint(segment, segment.sweep / 2, offset),
                            "end" : arcPoint(segment, segment.sweep, offset) });
            }
            else
            {
                skLineSegment(sketch, name ~ i, {
                            "start" : segment.from + offset * unitVector(segment.normal),
                            "end" : segment.to + offset * unitVector(segment.normal) });
            }
        }
    }
    skSolve(sketch);

    opExtrude(context, id + "extrude", {
                "entities" : qContainsPoint(qSketchRegion(id + "sketch"), planeToWorld(p, routePoint(route, 0 * meter))),
                "direction" : p.normal,
                "endBound" : BoundingType.BLIND,
                "endDepth" : dims.width / 2,
                "startBound" : BoundingType.BLIND,
                "startDepth" : dims.width / 2 });
    opDeleteBodies(context, id + "deleteSketch", { "entities" : qCreatedBy(id + "sketch", EntityType.BODY) });

    const band = qCreatedBy(id + "extrude", EntityType.BODY);
    setProperty(context, { "entities" : band, "propertyType" : PropertyType.APPEARANCE, "value" : color(0.5, 0.5, 0.5) });
    return band;
}

/**
 * Builds every link and joins them in a closed composite part, which it returns. Inner and outer
 * links alternate; an odd chain closes with a half link, inner at its first pin and outer at its second.
 */
function buildLinks(context is Context, id is Id, p is Plane, route is map, linkCount is number, dims is map) returns Query
{
    var joints = [];
    for (var i = 0; i < linkCount; i += 1)
    {
        joints = append(joints, planeToWorld(p, routePoint(route, i * route.length / linkCount)));
    }

    var kinds = [
        { "name" : "inner", "startInner" : true, "endInner" : true, "transforms" : [], "instanceNames" : [] },
        { "name" : "outer", "startInner" : false, "endInner" : false, "transforms" : [], "instanceNames" : [] },
        { "name" : "half", "startInner" : true, "endInner" : false, "transforms" : [], "instanceNames" : [] }
    ];
    for (var i = 0; i < linkCount; i += 1)
    {
        const isHalf = linkCount % 2 == 1 && i == linkCount - 1;
        const kind = isHalf ? 2 : i % 2;
        const toNext = normalize(joints[(i + 1) % linkCount] - joints[i]);
        kinds[kind].transforms = append(kinds[kind].transforms, toWorld(coordSystem(joints[i], toNext, p.normal)));
        kinds[kind].instanceNames = append(kinds[kind].instanceNames, "link" ~ i);
    }

    // One link of each kind at the world origin, copied to its places.
    var links = [];
    for (var kind in kinds)
    {
        if (size(kind.transforms) == 0)
        {
            continue;
        }
        const seedId = id + (kind.name ~ "Seed");
        const seed = buildLink(context, seedId, dims, kind.startInner, kind.endInner);
        opPattern(context, id + kind.name, {
                    "entities" : seed,
                    "transforms" : kind.transforms,
                    "instanceNames" : kind.instanceNames });
        opDeleteBodies(context, id + (kind.name ~ "DeleteSeed"), { "entities" : seed });
        links = append(links, qCreatedBy(id + kind.name, EntityType.BODY));
    }

    const allLinks = qUnion(links);
    setProperty(context, { "entities" : allLinks, "propertyType" : PropertyType.APPEARANCE, "value" : color(0.5, 0.5, 0.5) });
    opCreateCompositePart(context, id + "composite", { "bodies" : allLinks, "closed" : true });
    return qCompositePartsContaining(allLinks);
}

/**
 * Builds one link at the world origin: first pin at the origin, second one pitch along +X, pins
 * along Z. An inner end has rollers with a pin hole between plates next to the rollers; an outer end
 * has a solid pin through plates outside those. Returns its body.
 */
function buildLink(context is Context, id is Id, dims is map, startInner is boolean, endInner is boolean) returns Query
{
    const solids = qBodyType(qCreatedBy(id, EntityType.BODY), BodyType.SOLID);
    const innerPlate = dims.rollerWidth / 2;
    const outerPlate = innerPlate + dims.plateThickness;

    // Plates on both sides. A half link has a short plate at each level, overlapping in the middle.
    for (var side in [-1, 1])
    {
        const name = side == 1 ? "top" : "bottom";
        const startOffset = side * ((startInner ? innerPlate : outerPlate) + dims.plateThickness / 2);
        const endOffset = side * ((endInner ? innerPlate : outerPlate) + dims.plateThickness / 2);
        if (startInner == endInner)
        {
            linkPlate(context, id + name, dims, startOffset, true, true);
        }
        else
        {
            linkPlate(context, id + (name ~ "Start"), dims, startOffset, true, false);
            linkPlate(context, id + (name ~ "End"), dims, endOffset, false, true);
        }
    }

    var holes = [];
    const pinEnds = [startInner, endInner];
    for (var i = 0; i < 2; i += 1)
    {
        const x = i * dims.pitch;
        if (pinEnds[i])
        {
            pinCylinder(context, id + ("roller" ~ i), x, dims.rollerWidth, dims.rollerDiameter);
        }
        else
        {
            pinCylinder(context, id + ("pin" ~ i), x, dims.width, dims.pinDiameter);
        }
    }
    opBoolean(context, id + "union", { "tools" : solids, "operationType" : BooleanOperationType.UNION });

    for (var i = 0; i < 2; i += 1)
    {
        if (pinEnds[i])
        {
            pinCylinder(context, id + ("hole" ~ i), i * dims.pitch, dims.width, dims.pinDiameter);
            holes = append(holes, qCreatedBy(id + ("hole" ~ i), EntityType.BODY));
        }
    }
    if (size(holes) > 0)
    {
        opBoolean(context, id + "cutHoles", {
                    "tools" : qUnion(holes),
                    "targets" : qSubtraction(solids, qUnion(holes)),
                    "operationType" : BooleanOperationType.SUBTRACTION });
    }
    return solids;
}

/**
 * One link plate parallel to XY, centred at height z. An end with a pin is round about the pin; an
 * end without one is cut square just past the middle of the link.
 */
function linkPlate(context is Context, id is Id, dims is map, z is ValueWithUnits, startRound is boolean, endRound is boolean)
{
    const r = dims.height / 2;
    const startX = startRound ? 0 * meter : r;
    const endX = endRound ? dims.pitch : dims.pitch - r;
    const bottom = plane(vector(0 * meter, 0 * meter, z - dims.plateThickness / 2), vector(0, 0, 1), vector(1, 0, 0));

    const sketch = newSketchOnPlane(context, id + "sketch", { "sketchPlane" : bottom });
    skLineSegment(sketch, "top", { "start" : vector(startX, r), "end" : vector(endX, r) });
    skLineSegment(sketch, "bottom", { "start" : vector(startX, -r), "end" : vector(endX, -r) });
    if (startRound)
    {
        skArc(sketch, "start", { "start" : vector(startX, r), "mid" : vector(startX - r, 0 * meter), "end" : vector(startX, -r) });
    }
    else
    {
        skLineSegment(sketch, "start", { "start" : vector(startX, r), "end" : vector(startX, -r) });
    }
    if (endRound)
    {
        skArc(sketch, "end", { "start" : vector(endX, r), "mid" : vector(endX + r, 0 * meter), "end" : vector(endX, -r) });
    }
    else
    {
        skLineSegment(sketch, "end", { "start" : vector(endX, r), "end" : vector(endX, -r) });
    }
    skSolve(sketch);

    opExtrude(context, id + "extrude", {
                "entities" : qSketchRegion(id + "sketch"),
                "direction" : bottom.normal,
                "endBound" : BoundingType.BLIND,
                "endDepth" : dims.plateThickness });
    opDeleteBodies(context, id + "deleteSketch", { "entities" : qCreatedBy(id + "sketch", EntityType.BODY) });
}

/** A cylinder along Z, centred on the XY plane at (x, 0). */
function pinCylinder(context is Context, id is Id, x is ValueWithUnits, width is ValueWithUnits, diameter is ValueWithUnits)
{
    fCylinder(context, id, {
                "bottomCenter" : vector(x, 0 * meter, -width / 2),
                "topCenter" : vector(x, 0 * meter, width / 2),
                "radius" : diameter / 2 });
}

/**
 * Info box text: the path length, the chain it was rounded to and how much longer or shorter that
 * chain is. For two sprockets (`center` defined) also `fittingCenter`, the center distance that fits
 * that chain exactly, and how far that is from the current one.
 */
function chainRoundingInfo(pathLength is ValueWithUnits, linkCount is number, pitch is ValueWithUnits, center, fittingCenter) returns string
{
    const chainLength = linkCount * pitch;
    const info = "Pitch Length: " ~ mmText(pathLength, 3) ~ " mm";
    if (abs(chainLength - pathLength) < 0.0005 * millimeter)
    {
        return info ~ " = " ~ linkCount ~ " links, no rounding.";
    }
    const rounded = info ~ " = " ~ roundToPrecision(pathLength / pitch, 2) ~ " links, rounded to " ~ linkCount ~ ": chain "
        ~ mmText(chainLength, 3) ~ " mm (" ~ signedMmText(chainLength - pathLength, 3) ~ " mm).";
    if (center == undefined)
    {
        return rounded ~ " Center distance change is only shown for two guides.";
    }
    if (fittingCenter == undefined)
    {
        return rounded ~ " No center distance fits " ~ linkCount ~ " links.";
    }
    return rounded ~ " Center distance for " ~ linkCount ~ " links: " ~ mmText(fittingCenter, 3) ~ " mm ("
        ~ signedMmText(fittingCenter - center, 3) ~ " mm from " ~ mmText(center, 3) ~ " mm).";
}

/**
 * The center distance at which a chain around two inside guides (pin line radius r1 and r2) is
 * exactly `chainLength`, by Newton's method from `start`. Undefined if the guides would overlap.
 */
function twoSprocketCenter(r1 is ValueWithUnits, r2 is ValueWithUnits, pitch is ValueWithUnits, chainLength is ValueWithUnits, start is ValueWithUnits)
{
    const difference = r2 - r1;
    // Chain per radian of wrap, as in clockwiseRoute.
    const chain1 = pitch * radian / (2 * asin(pitch / (2 * r1)));
    const chain2 = pitch * radian / (2 * asin(pitch / (2 * r2)));
    const smallest = r1 + r2;

    var center = max(start, smallest);
    for (var i = 0; i < 50; i += 1)
    {
        const run = sqrt(center ^ 2 - difference ^ 2);
        const lean = asin(difference / center) / radian;
        const excess = 2 * run + chain1 * (PI - 2 * lean) + chain2 * (PI + 2 * lean) - chainLength;
        if (abs(excess) < 1e-7 * millimeter)
        {
            return center;
        }
        if (excess > 0 * meter && center <= smallest)
        {
            return undefined;
        }
        const slope = 2 * (center - (chain2 - chain1) * difference / center) / run;
        center = max(center - excess / slope, smallest);
    }
    return undefined;
}

/** A length in millimetres to `decimals` places, as text. */
function mmText(value is ValueWithUnits, decimals is number) returns string
{
    return "" ~ roundToPrecision(value / millimeter, decimals);
}

/** A length in millimetres to `decimals` places with a + or - sign, as text. */
function signedMmText(value is ValueWithUnits, decimals is number) returns string
{
    return (value >= 0 * millimeter ? "+" : "") ~ mmText(value, decimals);
}
