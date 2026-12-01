FeatureScript 3112;
import(path : "onshape/std/common.fs", version : "3112.0");

// Part Number Engrave (FRC 1690)
// Cuts a label (the part's name by default) into flat or cylindrical faces, so look-alike
// 3D printed parts (spacers, pulleys) can be sorted after printing.
// AutoCount numbers the faces instead: Text becomes a prefix, and the faces get
// <prefix>1, <prefix>2, ... (or from Start at) in the order of the face list (drag rows to reorder).
// Each row can add L / R and its own text after its number (2L, 4R, 3Lbrace); an L / R row can
// reuse the previous number (2R, 2L).
// Fillet inner edges rounds the floor of the letters.

export enum EngraveFont
{
    annotation { "Name" : "Open Sans Bold" }
    OPEN_SANS_BOLD,
    annotation { "Name" : "Arimo Bold" }
    ARIMO_BOLD,
    annotation { "Name" : "Noto Sans Bold" }
    NOTO_SANS_BOLD,
    annotation { "Name" : "Mono" }
    MONO,
    annotation { "Name" : "Stencil" }
    STENCIL
}

export enum CylinderTextDirection
{
    annotation { "Name" : "Along axis" }
    ALONG_AXIS,
    annotation { "Name" : "Around" }
    AROUND
}

const FONT_FILES = {
        EngraveFont.OPEN_SANS_BOLD : "OpenSans-Bold.ttf",
        EngraveFont.ARIMO_BOLD : "Arimo-Bold.ttf",
        EngraveFont.NOTO_SANS_BOLD : "NotoSans-Bold.ttf",
        EngraveFont.MONO : "DroidSansMono.ttf",
        EngraveFont.STENCIL : "AllertaStencil-Regular.ttf"
    };

const TEXT_HEIGHT_BOUNDS = {
            (meter) : [0.0005, 0.004, 0.2],
            (centimeter) : 0.4,
            (millimeter) : 4.0,
            (inch) : 0.16,
            (foot) : 0.013,
            (yard) : 0.0044
        } as LengthBoundSpec;

// 0.6 mm is three 0.2 mm layers: deep enough to read, shallow enough for thin spacer walls.
const DEPTH_BOUNDS = {
            (meter) : [0.0001, 0.0006, 0.05],
            (centimeter) : 0.06,
            (millimeter) : 0.6,
            (inch) : 0.024,
            (foot) : 0.002,
            (yard) : 0.0007
        } as LengthBoundSpec;

const START_BOUNDS = { (unitless) : [0, 1, 1e5] } as IntegerBoundSpec;

// Rounds the floor of the letters. Must stay below Depth; 0.2 mm is one print layer.
const FILLET_BOUNDS = {
            (meter) : [0.00001, 0.0002, 0.01],
            (centimeter) : 0.02,
            (millimeter) : 0.2,
            (inch) : 0.008,
            (foot) : 0.0007,
            (yard) : 0.0002
        } as LengthBoundSpec;

const REF_BOX =10 * millimeter;       // text box height used to measure the glyphs once
const MARGIN = 0.4 * millimeter;       // clear space kept between the text and the face's edges
const MIN_HEIGHT = 1 * millimeter;     // below this nothing prints legibly
const ON_FACE_TOLERANCE = 1e-6 * meter;

annotation { "Feature Type Name" : "Part Number Engrave",
             "Feature Type Description" : "Engrave the part's name (or any text) into flat or cylindrical faces.",
             "Feature Name Template" : "Engrave #text",
             "Editing Logic Function" : "engraveEditLogic" }
export const partNumberEngrave = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "AutoCount", "Default" : false,
                     "Description" : "Number the faces 1, 2, 3... in list order. Text becomes the prefix (A gives A1, A2, A3...)." }
        definition.autoCount is boolean;

        if (definition.autoCount)
        {
            // An array instead of one query so the rows can be dragged into the numbering order.
            // Selecting faces in the graphics area adds one row per face.
            annotation { "Name" : "Faces in order", "Item name" : "Face", "Driven query" : "face",
                         "Description" : "Face 1 gets number 1. Drag the rows to change the order." }
            definition.numberedFaces is array;
            for (var item in definition.numberedFaces)
            {
                annotation { "Name" : "Face", "MaxNumberOfPicks" : 1,
                             "Filter" : EntityType.FACE && (GeometryType.PLANE || GeometryType.CYLINDER) && ConstructionObject.NO && SketchObject.NO }
                item.face is Query;

                annotation { "Name" : "Left", "Default" : false, "Description" : "Adds L right after this face's number (2L)." }
                item.left is boolean;

                annotation { "Name" : "Right", "Default" : false, "Description" : "Adds R right after this face's number (4R)." }
                item.right is boolean;

                if (item.left || item.right)
                {
                    annotation { "Name" : "Same number as previous", "Default" : false,
                                 "Description" : "Don't count up: reuse the previous face's number, so 2R can be followed by 2L." }
                    item.sameNumber is boolean;
                }

                annotation { "Name" : "Extra text", "Default" : "", "Description" : "Added at the end of this face's label only." }
                item.extra is string;
            }

            annotation { "Name" : "Start at", "Description" : "Number engraved on the first face; the rest count up from it." }
            isInteger(definition.startAt, START_BOUNDS);
        }
        else
        {
            annotation { "Name" : "Faces",
                         "Filter" : EntityType.FACE && (GeometryType.PLANE || GeometryType.CYLINDER) && ConstructionObject.NO && SketchObject.NO }
            definition.faces is Query;
        }

        annotation { "Name" : "Text", "Default" : "",
                     "Description" : "Filled with the selected part's name. Type to change it; clear it to get the name back. With AutoCount: the prefix before each number (may be empty)." }
        definition.text is string;

        annotation { "Name" : "Text height", "Description" : "Height of the letters themselves (top of the tallest to bottom of the lowest)." }
        isLength(definition.height, TEXT_HEIGHT_BOUNDS);

        annotation { "Name" : "Depth" }
        isLength(definition.depth, DEPTH_BOUNDS);

        annotation { "Name" : "Fillet inner edges", "Default" : false,
                     "Description" : "Round the edges along the floor of the letters." }
        definition.filletInner is boolean;

        if (definition.filletInner)
        {
            annotation { "Name" : "Fillet radius" }
            isLength(definition.filletRadius, FILLET_BOUNDS);
        }

        annotation { "Name" : "Font", "Default" : EngraveFont.OPEN_SANS_BOLD }
        definition.font is EngraveFont;

        annotation { "Name" : "Text on cylinders", "UIHint" : UIHint.HORIZONTAL_ENUM, "Default" : CylinderTextDirection.ALONG_AXIS }
        definition.direction is CylinderTextDirection;

        annotation { "Name" : "Shrink to fit", "Default" : true }
        definition.fit is boolean;

        annotation { "Name" : "Position", "Description" : "Where around a cylinder (or around a flat face's bore) the text sits." }
        isAngle(definition.position, ANGLE_360_ZERO_DEFAULT_BOUNDS);

        annotation { "Name" : "Rotation" }
        isAngle(definition.rotation, ANGLE_360_ZERO_DEFAULT_BOUNDS);

        annotation { "Name" : "Flip text", "Default" : false }
        definition.flip is boolean;
    }
    {
        const faces = selectedFaces(context, definition);
        if (size(faces) == 0)
            throw regenError("Select the faces to engrave.", [definition.autoCount ? "numberedFaces" : "faces"]);
        if (!definition.autoCount && definition.text == "")
            throw regenError("Type the text to engrave.", ["text"]);
        if (definition.filletInner && definition.filletRadius >= definition.depth)
            throw regenError("Fillet radius must be smaller than Depth.", ["filletRadius", "depth"]);

        const font = FONT_FILES[definition.font];
        // Each different label is measured once (AutoCount gives every face its own label).
        var glyphs = {};

        var toolsByPart = {};
        var tempBodies = [];
        var notes = { "shrunk" : [], "warnings" : [] };
        var surfaces = [];
        for (var i = 0; i < size(faces); i += 1)
        {
            const face = faces[i].face;
            const part = evaluateQuery(context, qOwnerBody(face))[0];

            var faceDefinition = definition;
            faceDefinition.text = definition.autoCount ? definition.text ~ faces[i].number ~ faces[i].suffix : definition.text;
            if (glyphs[faceDefinition.text] == undefined)
                glyphs[faceDefinition.text] = measureText(context, id + ("measure" ~ size(glyphs)), faceDefinition.text, font);
            const glyph = glyphs[faceDefinition.text];

            surfaces = append(surfaces, evSurfaceDefinition(context, { "face" : face }));
            const result = engraveFace(context, id + ("face" ~ i), faceDefinition, face, part, glyph, font);
            toolsByPart[part] = append(toolsByPart[part] == undefined ? [] : toolsByPart[part], result.tool);
            tempBodies = concatenateArrays([tempBodies, result.temp]);
            if (result.height < definition.height)
                notes.shrunk = append(notes.shrunk, result.height);
            if (result.warning != undefined)
                notes.warnings = append(notes.warnings, result.warning);
        }

        // One subtract per part, after every face is measured: cutting earlier would change the
        // faces still waiting their turn.
        var cut = 0;
        for (var part, tools in toolsByPart)
        {
            opBoolean(context, id + ("cut" ~ cut), {
                        "tools" : qUnion(tools),
                        "targets" : part,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });
            cut += 1;
        }
        opDeleteBodies(context, id + "cleanup", { "entities" : qUnion(tempBodies) });

        if (definition.filletInner)
        {
            const warning = filletFloors(context, id, definition, surfaces);
            if (warning != undefined)
                notes.warnings = append(notes.warnings, warning);
        }

        reportNotes(context, id, notes);
    });

/**
 * Fills Text with the selected part's name until the user types their own. A feature can't read
 * part names while it regenerates, only here. With AutoCount, Text is a prefix and stays as typed.
 */
export function engraveEditLogic(context is Context, id is Id, oldDefinition is map, definition is map,
    specifiedParameters is map) returns map
{
    if (definition.autoCount)
    {
        // Turning AutoCount on: drop the part name filled in for plain mode, so the default
        // numbering is 1, 2, 3... A prefix the user typed is kept.
        if (oldDefinition.autoCount != true && specifiedParameters.text != true)
            definition.text = "";
        return definition;
    }

    const facesChanged = definition.faces != oldDefinition.faces;
    if ((facesChanged && specifiedParameters.text != true) || definition.text == "")
    {
        const faces = evaluateQuery(context, definition.faces);
        if (size(faces) > 0)
        {
            const name = try silent(getProperty(context, {
                            "entity" : qOwnerBody(faces[0]),
                            "propertyType" : PropertyType.NAME
                        }));
            if (name is string)
                definition.text = name;
        }
    }
    return definition;
}

/**
 * The faces to engrave, in numbering order, each with its number and what goes after it
 * (L / R, then its extra text). Empty AutoCount rows are skipped and take no number.
 * An L / R row with Same number as previous reuses the last number instead of counting up.
 */
function selectedFaces(context is Context, definition is map) returns array
{
    var faces = [];
    if (!definition.autoCount)
    {
        for (var face in evaluateQuery(context, definition.faces))
            faces = append(faces, { "face" : face, "number" : undefined, "suffix" : "" });
        return faces;
    }
    var number = undefined;
    for (var item in definition.numberedFaces)
    {
        // `== true` / `is string`: rows saved before these options existed have no value for them.
        const sided = item.left == true || item.right == true;
        const suffix = (item.left == true ? "L" : "") ~ (item.right == true ? "R" : "") ~
            (item.extra is string ? item.extra : "");
        for (var face in evaluateQuery(context, item.face))
        {
            // The first face always gets Start at, even if it asks to reuse a number.
            if (number == undefined)
                number = definition.startAt;
            else if (!(sided && item.sameNumber == true))
                number += 1;
            faces = append(faces, { "face" : face, "number" : number, "suffix" : suffix });
        }
    }
    return faces;
}

// ----- Text -----

/** Builds the text once on a scratch sketch to learn its real size and offset inside the box. */
function measureText(context is Context, id is Id, text is string, font is string) returns map
{
    const sketch = newSketchOnPlane(context, id + "sketch", { "sketchPlane" : plane(WORLD_ORIGIN, Z_DIRECTION, X_DIRECTION) });
    skText(sketch, "text", {
                "text" : text,
                "fontName" : font,
                "firstCorner" : vector(0 * meter, 0 * meter),
                "secondCorner" : vector(REF_BOX, REF_BOX)
            });
    skSolve(sketch);

    const edges = qCreatedBy(id + "sketch", EntityType.EDGE);
    if (isQueryEmpty(context, edges))
        throw regenError("The text has no letters to engrave.", ["text"]);
    const bounds = evBox3d(context, { "topology" : edges, "tight" : true });
    opDeleteBodies(context, id + "delete", { "entities" : qCreatedBy(id + "sketch", EntityType.BODY) });

    return {
            "width" : bounds.maxCorner[0] - bounds.minCorner[0],
            "height" : bounds.maxCorner[1] - bounds.minCorner[1],
            "centerX" : (bounds.maxCorner[0] + bounds.minCorner[0]) / 2,
            "centerY" : (bounds.maxCorner[1] + bounds.minCorner[1]) / 2
        };
}

/** Draws the text centred on the sketch plane's origin with letters exactly `height` tall. Returns its regions. */
function sketchText(context is Context, id is Id, sketchPlane is Plane, text is string, font is string, glyph is map, height) returns Query
{
    // Sketch text fills the box height with the font's full em box, so scale the box until the
    // letters themselves are `height` tall, then shift it so they sit centred on the origin.
    const s = height / glyph.height;
    const first = vector(-glyph.centerX * s, -glyph.centerY * s);
    const sketch = newSketchOnPlane(context, id, { "sketchPlane" : sketchPlane });
    skText(sketch, "text", {
                "text" : text,
                "fontName" : font,
                "firstCorner" : first,
                "secondCorner" : first + vector(REF_BOX, REF_BOX) * s
            });
    skSolve(sketch);

    // filterInnerLoops keeps the counters of 0, 4, 6, 8, 9 as islands instead of cutting them out.
    const regions = qSketchRegion(id, true);
    if (isQueryEmpty(context, regions))
        throw regenError("The text has no letters to engrave.", ["text"]);
    return regions;
}

// ----- Faces -----

function engraveFace(context is Context, id is Id, definition is map, face is Query, part is Query, glyph is map, font is string) returns map
{
    const surface = evSurfaceDefinition(context, { "face" : face });
    if (surface is Plane)
        return engraveFlat(context, id, definition, face, glyph, font);
    if (surface is Cylinder)
        return engraveCylinder(context, id, definition, face, part, surface, glyph, font);
    throw regenError("Only flat and cylindrical faces can be engraved.", [definition.autoCount ? "numberedFaces" : "faces"], face);
}

function engraveFlat(context is Context, id is Id, definition is map, face is Query, glyph is map, font is string) returns map
{
    const tangent = evFaceTangentPlane(context, { "face" : face, "parameter" : vector(0.5, 0.5) });
    const normal = tangent.normal; // points out of the part, so the text reads from outside
    const centre = project(tangent, evApproximateCentroid(context, { "entities" : face }));

    var origin;
    var x0;
    var y0;
    if (onFace(context, face, centre))
    {
        origin = centre;
        x0 = tangent.x;
        y0 = cross(normal, x0);
    }
    else
    {
        // The middle is a bore (pulley, spacer end): put the text in the ring of material at
        // `position`, its top towards the rim.
        const radial = cos(definition.position) * tangent.x + sin(definition.position) * cross(normal, tangent.x);
        const bounds = evBox3d(context, { "topology" : face, "tight" : true });
        const band = findBand(context, face, centre, radial, norm(bounds.maxCorner - bounds.minCorner));
        if (band == undefined)
            throw regenError("Couldn't find room for the text on this face. Try another Position.", [facesParameter(definition), "position"], face);
        origin = centre + radial * ((band.inner + band.outer) / 2);
        y0 = radial;
        x0 = cross(radial, normal);
    }
    const axes = orientText(definition, normal, x0, y0);

    const fitsAt = function(scale)
        {
            return rectFits(context, face, origin, axes.x, axes.y,
                glyph.width / glyph.height * definition.height * scale + 2 * MARGIN,
                definition.height * scale + 2 * MARGIN);
        };
    const fitted = fitHeight(definition, fitsAt(1) ? 1 : (definition.fit ? searchScale(fitsAt) : 1), face);
    const warning = (!definition.fit && !fitsAt(1)) ? "Text runs off a face. Turn on Shrink to fit or lower the height." : undefined;

    const sketchId = id + "sketch";
    const regions = sketchText(context, sketchId, plane(origin, normal, axes.x), definition.text, font, glyph, fitted);

    // Extrude both ways: the outer half cuts only air, and the cut never shares a face with the
    // part (coincident faces make booleans fail).
    opExtrude(context, id + "extrude", {
                "entities" : regions,
                "direction" : -normal,
                "endBound" : BoundingType.BLIND,
                "endDepth" : definition.depth,
                "startBound" : BoundingType.BLIND,
                "startDepth" : definition.depth
            });

    return {
            "tool" : qCreatedBy(id + "extrude", EntityType.BODY),
            "temp" : [qCreatedBy(sketchId, EntityType.BODY)],
            "height" : fitted,
            "warning" : warning
        };
}

function engraveCylinder(context is Context, id is Id, definition is map, face is Query, part is Query, cylinder is Cylinder, glyph is map, font is string) returns map
{
    const cs = cylinder.coordSystem;
    const axis = cs.zAxis;
    const r = cylinder.radius;

    const axialBox = evBox3d(context, { "topology" : face, "cSys" : cs, "tight" : true });
    const zMid = (axialBox.minCorner[2] + axialBox.maxCorner[2]) / 2;
    const length = axialBox.maxCorner[2] - axialBox.minCorner[2];

    var radial = cos(definition.position) * cs.xAxis + sin(definition.position) * yAxis(cs);
    var anchor = cs.origin + axis * zMid + radial * r;
    if (!onFace(context, face, anchor))
    {
        // A partial cylinder that doesn't reach `position`: use the middle of the face instead.
        const v = evApproximateCentroid(context, { "entities" : face }) - cs.origin;
        const perpendicular = v - axis * dot(v, axis);
        if (norm(perpendicular) < ON_FACE_TOLERANCE)
            throw regenError("Couldn't find room for the text on this face. Try another Position.", [facesParameter(definition), "position"], face);
        radial = normalize(perpendicular);
        anchor = cs.origin + axis * zMid + radial * r;
    }

    // Outside of a spacer: material is inside the cylinder. A bore: material is outside.
    const isOuter = !isQueryEmpty(context, qContainsPoint(part, anchor - radial * min(definition.depth, r) / 2));
    const normal = isOuter ? radial : -radial;
    const around = cross(axis, normal);
    const x0 = definition.direction == CylinderTextDirection.ALONG_AXIS ? axis : around;
    const axes = orientText(definition, normal, x0, cross(normal, x0));

    // How far the text reaches along the axis and around the curve, at full size.
    const w = glyph.width / glyph.height * definition.height;
    const h = definition.height;
    const alongExtent = abs(dot(axes.x, axis)) * w + abs(dot(axes.y, axis)) * h;
    const aroundExtent = abs(dot(axes.x, around)) * w + abs(dot(axes.y, around)) * h;
    const room = length - 2 * MARGIN;
    if (room <= 0 * meter)
        throw regenError("This face is too short to engrave.", [facesParameter(definition)], face);
    // Half the circumference at most, or the ends of the text turn away from view.
    const scaleToFit = min(1, min(room / alongExtent, PI * r / aroundExtent));
    const fitted = fitHeight(definition, definition.fit ? scaleToFit : 1, face);

    var warning = undefined;
    if (!definition.fit && scaleToFit < 1)
        warning = "Text runs off a face. Turn on Shrink to fit or lower the height.";
    if (isOuter)
    {
        const wall = wallThickness(context, part, cylinder);
        if (wall != undefined && definition.depth >= wall - MARGIN)
            warning = "Depth almost cuts through a spacer wall (" ~ toMm(wall) ~ " mm thick).";
    }

    // Draw on the plane touching the cylinder at the anchor, then wrap it on: next to the anchor
    // the wrap changes nothing, further out the letters bend onto the curve without stretching.
    const sketchId = id + "sketch";
    const regions = sketchText(context, sketchId, plane(anchor, normal, axes.x), definition.text, font, glyph, fitted);

    opWrap(context, id + "wrap", {
                "wrapType" : WrapType.SIMPLE,
                "entities" : regions,
                "source" : makeWrapPlane(plane(anchor, radial, axes.x), anchor, axes.x),
                "destination" : makeWrapCylinder(cylinder, anchor, axes.x)
            });
    const wrapped = qBodyType(qCreatedBy(id + "wrap", EntityType.BODY), BodyType.SHEET);

    // Thicken both ways for the same reason as the flat extrude; it also doesn't matter which
    // way the wrapped sheets face.
    opThicken(context, id + "thicken", {
                "entities" : wrapped,
                "thickness1" : definition.depth,
                "thickness2" : definition.depth
            });

    return {
            "tool" : qCreatedBy(id + "thicken", EntityType.BODY),
            "temp" : [qCreatedBy(sketchId, EntityType.BODY), wrapped],
            "height" : fitted,
            "warning" : warning
        };
}

// ----- Fillet -----

/**
 * Rounds the edges on the floor of the cut letters. The cut's faces keep the history of the
 * extrude/thicken tools, so they are found by id; of their edges, the floor ones are those that
 * sit Depth below the original face (the top edges lie on it). Returns a warning if it can't.
 */
function filletFloors(context is Context, id is Id, definition is map, surfaces is array)
{
    var floorEdges = [];
    for (var i = 0; i < size(surfaces); i += 1)
    {
        const cutFaces = qCreatedBy(id + ("face" ~ i), EntityType.FACE);
        for (var edge in evaluateQuery(context, qAdjacent(cutFaces, AdjacencyType.EDGE, EntityType.EDGE)))
        {
            const middle = evEdgeTangentLine(context, { "edge" : edge, "parameter" : 0.5 }).origin;
            // 3/4 Depth also skips the short upright edges at sharp letter corners (middle at 1/2).
            if (distanceFromSurface(surfaces[i], middle) > definition.depth * 0.75)
                floorEdges = append(floorEdges, edge);
        }
    }
    if (size(floorEdges) == 0)
        return "Couldn't find the floor edges to fillet.";

    var filleted = false;
    try silent
    {
        opFillet(context, id + "fillet", {
                    "entities" : qUnion(floorEdges),
                    "radius" : definition.filletRadius
                });
        filleted = true;
    }
    return filleted ? undefined : "Fillet failed (letter strokes too thin for the radius?). Lower Fillet radius.";
}

/** How far a point is from the (untrimmed) plane or cylinder the text was engraved into. */
function distanceFromSurface(surface, point is Vector)
{
    if (surface is Plane)
        return abs(dot(point - surface.origin, surface.normal));
    const cs = surface.coordSystem;
    const v = point - cs.origin;
    return abs(norm(v - cs.zAxis * dot(v, cs.zAxis)) - surface.radius);
}

// ----- Helpers -----

/** The face selection field currently shown, for pointing errors at it. */
function facesParameter(definition is map) returns string
{
    return definition.autoCount ? "numberedFaces" : "faces";
}

/** Applies Rotation and Flip text to the text's starting axes. */
function orientText(definition is map, normal is Vector, x0 is Vector, y0 is Vector) returns map
{
    const angle = definition.rotation + (definition.flip ? 180 * degree : 0 * degree);
    const x = normalize(cos(angle) * x0 + sin(angle) * y0);
    return { "x" : x, "y" : cross(normal, x) };
}

function fitHeight(definition is map, scale is number, face is Query)
{
    const height = definition.height * scale;
    if (height < MIN_HEIGHT)
        throw regenError("The text doesn't fit on this face even at " ~ toMm(MIN_HEIGHT) ~ " mm. Shorten the text.", ["text"], face);
    return height;
}

/** Largest scale (0 to 1) at which `fits` still holds. */
function searchScale(fits is function) returns number
{
    var low = 0;
    var high = 1;
    for (var i = 0; i < 12; i += 1)
    {
        const mid = (low + high) / 2;
        if (fits(mid))
            low = mid;
        else
            high = mid;
    }
    return low;
}

function onFace(context is Context, face is Query, point is Vector) returns boolean
{
    return evDistance(context, { "side0" : face, "side1" : point }).distance < ON_FACE_TOLERANCE;
}

/** True when a w × h rectangle centred on `origin` lies on the face (checked on a 7 × 5 grid). */
function rectFits(context is Context, face is Query, origin is Vector, x is Vector, y is Vector, w, h) returns boolean
{
    for (var i = 0; i <= 6; i += 1)
    {
        for (var j = 0; j <= 4; j += 1)
        {
            const point = origin + x * (w * (i / 6 - 0.5)) + y * (h * (j / 4 - 0.5));
            if (!onFace(context, face, point))
                return false;
        }
    }
    return true;
}

/** Walks out from `centre` along `direction` and returns where the first stretch of face starts and ends. */
function findBand(context is Context, face is Query, centre is Vector, direction is Vector, reach)
{
    const steps = 200;
    var inner = undefined;
    var outer = undefined;
    for (var i = 1; i <= steps; i += 1)
    {
        const r = reach * i / steps;
        if (onFace(context, face, centre + direction * r))
        {
            if (inner == undefined)
                inner = r;
            outer = r;
        }
        else if (inner != undefined)
            break;
    }
    return inner == undefined ? undefined : { "inner" : inner, "outer" : outer };
}

/** Wall between this outer cylinder and the largest bore on the same axis, if the part has one. */
function wallThickness(context is Context, part is Query, cylinder is Cylinder)
{
    const cs = cylinder.coordSystem;
    var bore = undefined;
    for (var other in evaluateQuery(context, qGeometry(qOwnedByBody(part, EntityType.FACE), GeometryType.CYLINDER)))
    {
        const definition = evSurfaceDefinition(context, { "face" : other });
        if (!(definition is Cylinder) || definition.radius >= cylinder.radius - ON_FACE_TOLERANCE)
            continue;
        if (!parallelVectors(definition.coordSystem.zAxis, cs.zAxis))
            continue;
        const v = definition.coordSystem.origin - cs.origin;
        if (norm(v - cs.zAxis * dot(v, cs.zAxis)) > 1e-5 * meter)
            continue;
        if (bore == undefined || definition.radius > bore)
            bore = definition.radius;
    }
    return bore == undefined ? undefined : cylinder.radius - bore;
}

function reportNotes(context is Context, id is Id, notes is map)
{
    if (size(notes.warnings) > 0)
    {
        reportFeatureWarning(context, id, notes.warnings[0]);
        return;
    }
    if (size(notes.shrunk) > 0)
    {
        var smallest = notes.shrunk[0];
        for (var height in notes.shrunk)
            smallest = min(smallest, height);
        reportFeatureInfo(context, id, "Text shrunk to fit: " ~ toMm(smallest) ~ " mm tall on the smallest face.");
    }
}

function toMm(value) returns string
{
    return toString(round(value / millimeter * 100) / 100);
}
