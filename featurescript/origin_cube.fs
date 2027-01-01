FeatureScript 3044;
import(path : "onshape/std/geometry.fs", version : "3044.0");

/**
 * ORBIT ORIGIN CUBE: a see-through shape at the origin with a mate connector, plus design
 * variables and calculator functions for the rest of the part studio.
 *
 * Based on "Origin Cube" by Jonathan Mi (https://www.frcdesign.org/), which used assets from
 * Alex Kempen, Eliot D. and TLamp. This version imports nothing but the Onshape std library:
 *   - the cube and sphere are built here (the original imported them from a part studio);
 *     the Cat shape is gone
 *   - the belt, chain and gear calculators are written here (the original imported a function
 *     library), with the same math as Orbit Belt Gen and Orbit Chain Gen. Their names are new.
 *   - the bolt, heat-set insert and FRC variables keep the original names and values, so
 *     expressions like #ClearanceFit_M5 keep working when this replaces the original
 *
 * Variables only exist for features BELOW this one, so keep it first in the feature tree.
 *
 * Functions it adds (call them in any expression, e.g. #Belt5mm_CC(18, 36, 110)):
 *   Belt3mm_ / Belt5mm_ / BeltRT25_
 *     _PD(teeth)                        pulley pitch diameter
 *     _CC(teeth1, teeth2, beltTeeth)    center distance for that belt
 *     _Teeth(teeth1, teeth2, center)    belt teeth that fit that center (not rounded)
 *   Chain25_ / Chain35_
 *     _PD(teeth)                        sprocket pitch diameter
 *     _CC(teeth1, teeth2, links)        center distance for that many links
 *     _Links(teeth1, teeth2, center)    links that fit that center (not rounded)
 *   Gear20DP_ / Gear32DP_
 *     _PD(teeth)                        gear pitch diameter
 *     _CC(teeth1, teeth2)               center distance of two meshing gears
 */

export enum OriginType
{
    annotation { "Name" : "Cube" }
    Cube,
    annotation { "Name" : "Sphere" }
    Sphere,
    annotation { "Name" : "None (variables only)" }
    None
}

export enum GroundLocation
{
    annotation { "Name" : "Top" }
    Top,
    annotation { "Name" : "Middle" }
    Middle,
    annotation { "Name" : "Bottom" }
    Bottom
}

const SHAPE_SIZE_BOUNDS = { (inch) : [0.01, 2, 10000], (millimeter) : 50 } as LengthBoundSpec;
const DEFAULT_SHAPE_SIZE = 2 * inch;

/** Pitches of the belts and chains the calculators know. */
const BELT_3MM_PITCH = 3 * millimeter;
const BELT_5MM_PITCH = 5 * millimeter;
const BELT_RT25_PITCH = 0.25 * inch;
const CHAIN_25_PITCH = 0.25 * inch;
const CHAIN_35_PITCH = 0.375 * inch;

/** Look of the origin shape: grey and see-through, almost no mass, left out of the BOM. */
const SHAPE_COLOR = color(0.5, 0.5, 0.5, 0.25);
const SHAPE_DENSITY = 0.00001 * gram / centimeter ^ 3;

annotation { "Feature Type Name" : "Origin Cube",
             "Feature Name Template" : "#_name",
             "Feature Type Description" : "Puts a see-through cube or sphere with a mate connector at the origin, and adds bolt, insert and FRC variables and belt, chain and gear calculator functions for the features below it. Keep it first in the feature tree." }
export const originCube = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Origin object", "Default" : OriginType.Cube, "UIHint" : [UIHint.SHOW_LABEL, UIHint.REMEMBER_PREVIOUS_VALUE] }
        definition.shape is OriginType;

        if (definition.shape != OriginType.None)
        {
            annotation { "Name" : "Origin location", "Default" : GroundLocation.Top, "UIHint" : [UIHint.SHOW_LABEL, UIHint.REMEMBER_PREVIOUS_VALUE],
                         "Description" : "Top: the origin is on the shape's top face. Bottom: on its bottom face." }
            definition.gLoc is GroundLocation;
        }

        annotation { "Name" : "All functions", "Default" : true, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        definition.AllFunctions is boolean;

        annotation { "Group Name" : "Functions", "Collapsed By Default" : false, "Driving Parameter" : "AllFunctions" }
        {
            if (!definition.AllFunctions)
            {
                annotation { "Name" : "3mm belts", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.BELT3 is boolean;

                annotation { "Name" : "5mm belts", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.BELT5 is boolean;

                annotation { "Name" : "RT25 belts", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.BELTRT25 is boolean;

                annotation { "Name" : "#25 chain", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.CHAIN25 is boolean;

                annotation { "Name" : "#35 chain", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.CHAIN35 is boolean;

                annotation { "Name" : "20DP gears", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.GEAR20 is boolean;

                annotation { "Name" : "32DP gears", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.GEAR32 is boolean;
            }
        }

        annotation { "Name" : "All variables", "Default" : true, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        definition.AllVariables is boolean;

        annotation { "Group Name" : "Variables", "Collapsed By Default" : false, "Driving Parameter" : "AllVariables" }
        {
            if (!definition.AllVariables)
            {
                annotation { "Name" : "Standard bolt fits", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.BoltVariables is boolean;

                annotation { "Name" : "Heat-set inserts", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.HeatsetInserts is boolean;

                annotation { "Name" : "FRC related", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                definition.FRCRelated is boolean;
            }
        }

        annotation { "Name" : "Advanced options", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
        definition.advOptions is boolean;

        annotation { "Group Name" : "Advanced options", "Collapsed By Default" : false, "Driving Parameter" : "advOptions" }
        {
            if (definition.advOptions)
            {
                annotation { "Name" : "Override feature lockout", "Default" : false, "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE,
                             "Description" : "Hide the warning when this feature is not first in the feature tree." }
                definition.locationOverride is boolean;

                annotation { "Name" : "Origin shape size", "UIHint" : UIHint.REMEMBER_PREVIOUS_VALUE }
                isLength(definition.shapeSize, SHAPE_SIZE_BOUNDS);
            }
        }
    }
    {
        const shapeSize = definition.advOptions ? definition.shapeSize : DEFAULT_SHAPE_SIZE;
        const lockoutOff = definition.advOptions && definition.locationOverride;

        const otherBodies = qSubtraction(qEverything(EntityType.BODY), qDefaultBodies());
        if (!lockoutOff && !isQueryEmpty(context, qModifiableEntityFilter(otherBodies)))
        {
            reportFeatureWarning(context, id, "Origin Cube should be the first feature in the part studio: the variables it adds only work for features below it. Drag it to the top of the feature tree, or turn on Advanced options > Override feature lockout.");
        }

        if (definition.shape != OriginType.None)
        {
            buildOriginShape(context, id, definition.shape, definition.gLoc, shapeSize);
        }

        addFunctions(context, definition);
        addVariables(context, definition);

        setFeatureComputedParameter(context, id, {
                    "name" : "_name",
                    "value" : definition.shape == OriginType.None ? "Origin Variables" : "Origin " ~ toString(definition.shape)
                });
    }, {});

/**
 * The see-through cube or sphere, `size` across, placed so the origin is on its top face, in its
 * middle or on its bottom face, with a mate connector at the origin.
 */
function buildOriginShape(context is Context, id is Id, shape is OriginType, location is GroundLocation, size is ValueWithUnits)
{
    const half = size / 2;
    const zOffset = {
            GroundLocation.Top : -half,
            GroundLocation.Middle : 0 * meter,
            GroundLocation.Bottom : half
        }[location];
    const center = vector(0 * meter, 0 * meter, zOffset);

    if (shape == OriginType.Cube)
    {
        fCuboid(context, id + "shape", {
                    "corner1" : center - vector(half, half, half),
                    "corner2" : center + vector(half, half, half)
                });
    }
    else
    {
        fSphere(context, id + "shape", { "center" : center, "radius" : half });
    }
    const body = qCreatedBy(id + "shape", EntityType.BODY);

    setProperty(context, { "entities" : body, "propertyType" : PropertyType.NAME, "value" : "Origin " ~ toString(shape) });
    setProperty(context, { "entities" : body, "propertyType" : PropertyType.APPEARANCE, "value" : SHAPE_COLOR });
    setProperty(context, { "entities" : body, "propertyType" : PropertyType.MATERIAL, "value" : material("Origin Cube Material", SHAPE_DENSITY) });
    setProperty(context, { "entities" : body, "propertyType" : PropertyType.EXCLUDE_FROM_BOM, "value" : true });

    opMateConnector(context, id + "mateConnector", {
                "coordSystem" : WORLD_COORD_SYSTEM,
                "owner" : body
            });
}

//////////////////////////////////////////////////////////////////////////////////////////////////
// Calculator functions
//////////////////////////////////////////////////////////////////////////////////////////////////

function addFunctions(context is Context, definition is map)
{
    const all = definition.AllFunctions;

    if (all || definition.BELT3)
        addBeltFunctions(context, "Belt3mm", "3mm", BELT_3MM_PITCH);

    if (all || definition.BELT5)
        addBeltFunctions(context, "Belt5mm", "5mm", BELT_5MM_PITCH);

    if (all || definition.BELTRT25)
        addBeltFunctions(context, "BeltRT25", "RT25", BELT_RT25_PITCH);

    if (all || definition.CHAIN25)
    {
        addChainFunctions(context, "Chain25", "#25", CHAIN_25_PITCH);
        setVariable(context, "SprocketOD_25_Offset", (0.25 / 2) * inch, "Radius Offset for #25 Sprocket OD from PD");
    }

    if (all || definition.CHAIN35)
    {
        addChainFunctions(context, "Chain35", "#35", CHAIN_35_PITCH);
        setVariable(context, "SprocketOD_35_Offset", (0.375 / 2) * inch, "Radius Offset for #35 Sprocket OD from PD");
    }

    if (all || definition.GEAR20)
    {
        addGearFunctions(context, "Gear20DP", "20DP", 20);
        setVariable(context, "GearOD_20DP_Offset", (0.1 / 2) * inch, "Radius Offset for 20DP Gear OD from PD");
    }

    if (all || definition.GEAR32)
    {
        addGearFunctions(context, "Gear32DP", "32DP", 32);
        setVariable(context, "GearOD_32DP_Offset", (0.0625 / 2) * inch, "Radius Offset for 32DP Gear OD from PD");
    }
}

/** <prefix>_PD, <prefix>_CC and <prefix>_Teeth for a timing belt of this pitch. */
function addBeltFunctions(context is Context, prefix is string, label is string, pitch is ValueWithUnits)
{
    setVariable(context, prefix ~ "_PD",
        function(teeth) { return teeth * pitch / PI; },
        label ~ " pulley pitch diameter: (teeth)");

    setVariable(context, prefix ~ "_CC",
        function(teeth1, teeth2, beltTeeth) { return wrapCenter(teeth1, teeth2, beltTeeth, pitch); },
        label ~ " belt center distance: (pulley 1 teeth, pulley 2 teeth, belt teeth)");

    setVariable(context, prefix ~ "_Teeth",
        function(teeth1, teeth2, center) { return wrapLength(teeth1, teeth2, center, pitch) / pitch; },
        label ~ " belt teeth that fit a center distance, not rounded: (pulley 1 teeth, pulley 2 teeth, center)");
}

/**
 * <prefix>_PD, <prefix>_CC and <prefix>_Links for a roller chain of this pitch. The chain wraps
 * each sprocket like a belt on a circle of radius teeth * pitch / 2pi, the same as Orbit Chain Gen.
 */
function addChainFunctions(context is Context, prefix is string, label is string, pitch is ValueWithUnits)
{
    setVariable(context, prefix ~ "_PD",
        function(teeth) { return pitch / sin(PI * radian / teeth); },
        label ~ " sprocket pitch diameter: (teeth)");

    setVariable(context, prefix ~ "_CC",
        function(teeth1, teeth2, links) { return wrapCenter(teeth1, teeth2, links, pitch); },
        label ~ " chain center distance: (sprocket 1 teeth, sprocket 2 teeth, links)");

    setVariable(context, prefix ~ "_Links",
        function(teeth1, teeth2, center) { return wrapLength(teeth1, teeth2, center, pitch) / pitch; },
        label ~ " chain links that fit a center distance, not rounded: (sprocket 1 teeth, sprocket 2 teeth, center)");
}

/** <prefix>_PD and <prefix>_CC for spur gears of this diametral pitch (teeth per inch of PD). */
function addGearFunctions(context is Context, prefix is string, label is string, diametralPitch is number)
{
    setVariable(context, prefix ~ "_PD",
        function(teeth) { return teeth / diametralPitch * inch; },
        label ~ " gear pitch diameter: (teeth)");

    setVariable(context, prefix ~ "_CC",
        function(teeth1, teeth2) { return (teeth1 + teeth2) / (2 * diametralPitch) * inch; },
        label ~ " gear center distance: (gear 1 teeth, gear 2 teeth)");
}

/** Length of an open belt or chain around two wheels of teeth1 and teeth2, `center` apart. */
function wrapLength(teeth1, teeth2, center, pitch is ValueWithUnits) returns ValueWithUnits
{
    const r1 = teeth1 * pitch / (2 * PI);
    const r2 = teeth2 * pitch / (2 * PI);
    if (center <= abs(r1 - r2))
    {
        throw regenError("The center distance is too short for these teeth counts: the wheels overlap.");
    }
    return twoPulleyLength(r1, r2, center);
}

/** Center distance at which an open belt or chain of `count` pitches fits around two wheels. */
function wrapCenter(teeth1, teeth2, count, pitch is ValueWithUnits) returns ValueWithUnits
{
    const r1 = teeth1 * pitch / (2 * PI);
    const r2 = teeth2 * pitch / (2 * PI);
    const length = count * pitch;
    const start = max((length - PI * (r1 + r2)) / 2, abs(r1 - r2));
    const center = twoPulleyCenter(r1, r2, length, start);
    if (center == undefined)
    {
        throw regenError("The belt or chain is too short to go around these two wheels.");
    }
    return center;
}

/** Pitch length of an open belt around two pulleys of pitch radius r1 and r2, `center` apart. */
function twoPulleyLength(r1 is ValueWithUnits, r2 is ValueWithUnits, center is ValueWithUnits) returns ValueWithUnits
{
    const delta = abs(r1 - r2);
    return 2 * sqrt(center ^ 2 - delta ^ 2) + PI * (r1 + r2) + 2 * delta * asin(delta / center) / radian;
}

/**
 * The center distance at which an open belt around two pulleys (pitch radius r1 and r2) is exactly
 * `beltLength`, found by Newton's method from `start` (the length changes by 2 cos(wrap angle) per
 * unit of center distance). Undefined if no center distance gives that length.
 */
function twoPulleyCenter(r1 is ValueWithUnits, r2 is ValueWithUnits, beltLength is ValueWithUnits, start is ValueWithUnits)
{
    const delta = abs(r1 - r2);
    const smallest = delta * (1 + 1e-9) + 1e-9 * millimeter;
    if (beltLength < twoPulleyLength(r1, r2, smallest))
    {
        return undefined;
    }
    var center = max(start, smallest);
    for (var i = 0; i < 50; i += 1)
    {
        const error = twoPulleyLength(r1, r2, center) - beltLength;
        if (abs(error) < 1e-7 * millimeter)
        {
            break;
        }
        center = max(center - error * center / (2 * sqrt(center ^ 2 - delta ^ 2)), smallest);
    }
    return center;
}

//////////////////////////////////////////////////////////////////////////////////////////////////
// Variables (names and values as in the original Origin Cube)
//////////////////////////////////////////////////////////////////////////////////////////////////

function addVariables(context is Context, definition is map)
{
    const all = definition.AllVariables;
    if (all || definition.FRCRelated)
        setVariables(context, FRC_VARIABLES);
    if (all || definition.BoltVariables)
        setVariables(context, BOLT_VARIABLES);
    if (all || definition.HeatsetInserts)
        setVariables(context, HEATSET_VARIABLES);
}

function setVariables(context is Context, variables is array)
{
    for (var v in variables)
    {
        setVariable(context, v[0], v[1], v[2]);
    }
}

/** [name, value, description] */
const FRC_VARIABLES = [
    ["MK4i_Chassis2Ground_Clearance", 1.75 * inch, "Ground Clearance Offset for MK4i Modules (With Standard Mounting Style)"],
    ["MK4i_TubeOffset", 4.25 * inch, "Tube length offset for MK4i Modules"]
];

const BOLT_VARIABLES = [
    // Imperial tap sizes
    ["TapSize_0_80", 0.0469 * inch, "#0-80 Tap Size Hole Diameter"],
    ["TapSize_1_72", 0.0595 * inch, "#1-72 Tap Size Hole Diameter"],
    ["TapSize_2_56", 0.0700 * inch, "#2-56 Tap Size Hole Diameter"],
    ["TapSize_3_48", 0.0790 * inch, "#3-48 Tap Size Hole Diameter"],
    ["TapSize_4_40", 0.0890 * inch, "#4-40 Tap Size Hole Diameter"],
    ["TapSize_5_40", 0.102 * inch, "#5-40 Tap Size Hole Diameter"],
    ["TapSize_6_32", 0.1065 * inch, "#6-32 Tap Size Hole Diameter"],
    ["TapSize_8_32", 0.1360 * inch, "#8-32 Tap Size Hole Diameter"],
    ["TapSize_10_24", 0.150 * inch, "#10-24 Tap Size Hole Diameter"],
    ["TapSize_10_32", 0.1590 * inch, "#10-32 Tap Size Hole Diameter"],
    ["TapSize_1d4_20", 0.2010 * inch, "1/4\"-20 Tap Size Hole Diameter"],
    ["TapSize_1d4_28", 0.2130 * inch, "1/4\"-28 Tap Size Hole Diameter"],
    ["TapSize_5d16_18", 0.2570 * inch, "5/16\"-18 Tap Size Hole Diameter"],
    ["TapSize_3d8_16", 0.3125 * inch, "3/8\"-16 Tap Size Hole Diameter"],
    ["TapSize_1d2_13", 0.4219 * inch, "1/2\"-13 Tap Size Hole Diameter"],

    // Metric tap sizes
    ["TapSize_M1p5", 1.25 * millimeter, "M1.5 Tap Size Hole Diameter"],
    ["TapSize_M1p6", 1.35 * millimeter, "M1.6 Tap Size Hole Diameter"],
    ["TapSize_M1p8", 1.55 * millimeter, "M1.8 Tap Size Hole Diameter"],
    ["TapSize_M2", 1.75 * millimeter, "M2 Tap Size Hole Diameter"],
    ["TapSize_M2p2", 1.9 * millimeter, "M2.2 Tap Size Hole Diameter"],
    ["TapSize_M2p5", 2.2 * millimeter, "M2.5 Tap Size Hole Diameter"],
    ["TapSize_M3", 2.7 * millimeter, "M3 Tap Size Hole Diameter"],
    ["TapSize_M3p5", 3.1 * millimeter, "M3.5 Tap Size Hole Diameter"],
    ["TapSize_M4", 3.5 * millimeter, "M4 Tap Size Hole Diameter"],
    ["TapSize_M4p5", 4 * millimeter, "M4.5 Tap Size Hole Diameter"],
    ["TapSize_M5", 4.5 * millimeter, "M5 Tap Size Hole Diameter"],
    ["TapSize_M6", 5.4 * millimeter, "M6 Tap Size Hole Diameter"],
    ["TapSize_M7", 6.4 * millimeter, "M7 Tap Size Hole Diameter"],
    ["TapSize_M85", 7.2 * millimeter, "M8.5 Tap Size Hole Diameter"],
    ["TapSize_M9", 8.20 * millimeter, "M9 Tap Size Hole Diameter"],
    ["TapSize_M10", 9 * millimeter, "M10 Tap Size Hole Diameter"],

    // Imperial close fit
    ["CloseFit_0_80", 0.0635 * inch, "#0-80 Close Fit Hole Diameter"],
    ["CloseFit_1_72", 0.0760 * inch, "#1-72 Close Fit Hole Diameter"],
    ["CloseFit_2_56", 0.0890 * inch, "#2-56 Close Fit Hole Diameter"],
    ["CloseFit_3_48", 0.1040 * inch, "#3-48 Close Fit Hole Diameter"],
    ["CloseFit_4_40", 0.1160 * inch, "#4-40 Close Fit Hole Diameter"],
    ["CloseFit_5_40", 0.1360 * inch, "#5-40 Close Fit Hole Diameter"],
    ["CloseFit_6_32", 0.1440 * inch, "#6-32 Close Fit Hole Diameter"],
    ["CloseFit_8_32", 0.1695 * inch, "#8-32 Close Fit Hole Diameter"],
    ["CloseFit_10_24", 0.196 * inch, "#10-24 Close Fit Hole Diameter"],
    ["CloseFit_10_32", 0.1960 * inch, "#10-32 Close Fit Hole Diameter"],
    ["CloseFit_1d4_20", 0.2570 * inch, "1/4\"-20 Close Fit Hole Diameter"],
    ["CloseFit_1d4_28", 0.2570 * inch, "1/4\"-28 Close Fit Hole Diameter"],
    ["CloseFit_5d16_18", 0.3230 * inch, "5/16\"-18 Close Fit Hole Diameter"],
    ["CloseFit_3d8_16", 0.3860 * inch, "3/8\"-16 Close Fit Hole Diameter"],
    ["CloseFit_1d2_13", 0.5156 * inch, "1/2\"-13 Close Fit Hole Diameter"],

    // Metric close fit
    ["CloseFit_M1p5", 1.6 * millimeter, "M1.5 Close Fit Hole Diameter"],
    ["CloseFit_M1p6", 1.70 * millimeter, "M1.6 Close Fit Hole Diameter"],
    ["CloseFit_M1p8", 1.90 * millimeter, "M1.8 Close Fit Hole Diameter"],
    ["CloseFit_M2", 2.1 * millimeter, "M2 Close Fit Hole Diameter"],
    ["CloseFit_M2p2", 2.3 * millimeter, "M2.2 Close Fit Hole Diameter"],
    ["CloseFit_M2p5", 2.65 * millimeter, "M2.5 Close Fit Hole Diameter"],
    ["CloseFit_M3", 3.15 * millimeter, "M3 Close Fit Hole Diameter"],
    ["CloseFit_M3p5", 3.7 * millimeter, "M3.5 Close Fit Hole Diameter"],
    ["CloseFit_M4", 4.2 * millimeter, "M4 Close Fit Hole Diameter"],
    ["CloseFit_M4p5", 4.75 * millimeter, "M4.5 Close Fit Hole Diameter"],
    ["CloseFit_M5", 5.25 * millimeter, "M5 Close Fit Hole Diameter"],
    ["CloseFit_M6", 6.3 * millimeter, "M6 Close Fit Hole Diameter"],
    ["CloseFit_M7", 7.4 * millimeter, "M7 Close Fit Hole Diameter"],
    ["CloseFit_M8", 8.4 * millimeter, "M8 Close Fit Hole Diameter"],
    ["CloseFit_M9", 9.5 * millimeter, "M9 Close Fit Hole Diameter"],
    ["CloseFit_M10", 10.5 * millimeter, "M10 Close Fit Hole Diameter"],

    // Imperial clearance fit
    ["ClearanceFit_0_80", 0.0700 * inch, "#0-80 Clearance Fit Hole Diameter"],
    ["ClearanceFit_1_72", 0.0810 * inch, "#1-72 Clearance Fit Hole Diameter"],
    ["ClearanceFit_2_56", 0.0960 * inch, "#2-56 Clearance Fit Hole Diameter"],
    ["ClearanceFit_3_48", 0.1065 * inch, "#3-48 Clearance Fit Hole Diameter"],
    ["ClearanceFit_4_40", 0.1285 * inch, "#4-40 Clearance Fit Hole Diameter"],
    ["ClearanceFit_5_40", 0.1405 * inch, "#5-40 Clearance Fit Hole Diameter"],
    ["ClearanceFit_6_32", 0.1495 * inch, "#6-32 Clearance Fit Hole Diameter"],
    ["ClearanceFit_8_32", 0.1770 * inch, "#8-32 Clearance Fit Hole Diameter"],
    ["ClearanceFit_10_24", 0.2010 * inch, "#10-24 Clearance Fit Hole Diameter"],
    ["ClearanceFit_10_32", 0.2010 * inch, "#10-32 Clearance Fit Hole Diameter"],
    ["ClearanceFit_1d4_20", 0.2660 * inch, "1/4\"-20 Clearance Fit Hole Diameter"],
    ["ClearanceFit_1d4_28", 0.2660 * inch, "1/4\"-28 Clearance Fit Hole Diameter"],
    ["ClearanceFit_5d16_18", 0.3320 * inch, "5/16\"-18 Clearance Fit Hole Diameter"],
    ["ClearanceFit_3d8_16", 0.3970 * inch, "3/8\"-16 Clearance Fit Hole Diameter"],
    ["ClearanceFit_1d2_13", 0.5312 * inch, "1/2\"-13 Clearance Fit Hole Diameter"],

    // Metric clearance fit
    ["ClearanceFit_M1p5", 1.65 * millimeter, "M1.5 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M1p6", 1.75 * millimeter, "M1.6 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M1p8", 2 * millimeter, "M1.8 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M2", 2.2 * millimeter, "M2 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M2p2", 2.4 * millimeter, "M2.2 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M2p5", 2.75 * millimeter, "M2.5 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M3", 3.30 * millimeter, "M3 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M3p5", 3.85 * millimeter, "M3.5 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M4", 4.50 * millimeter, "M4 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M4p5", 5 * millimeter, "M4.5 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M5", 5.25 * millimeter, "M5 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M6", 6.6 * millimeter, "M6 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M7", 7.7 * millimeter, "M7 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M8", 8.8 * millimeter, "M8 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M9", 9.9 * millimeter, "M9 Clearance Fit Hole Diameter"],
    ["ClearanceFit_M10", 11 * millimeter, "M10 Clearance Fit Hole Diameter"]
];

const HEATSET_VARIABLES = [
    // Imperial
    ["HSI_2", 0.1285 * inch, "#2 Heat Set Insert Hole Diameter"],
    ["HSI_4", 0.1590 * inch, "#4 Heat Set Insert Hole Diameter"],
    ["HSI_6", 0.1910 * inch, "#6 Heat Set Insert Hole Diameter"],
    ["HSI_8", 0.2210 * inch, "#8 Heat Set Insert Hole Diameter"],
    ["HSI_10", 0.2570 * inch, "#10 Heat Set Insert Hole Diameter"],
    ["HSI_1d4", 0.3160 * inch, "1/4\" Heat Set Insert Hole Diameter"],
    // Metric
    ["HSI_M2", 3.3 * millimeter, "M2 Heat Set Insert Hole Diameter"],
    ["HSI_M2p5", 3.9 * millimeter, "M2.5 Heat Set Insert Hole Diameter"],
    ["HSI_M3", 4 * millimeter, "M3 Heat Set Insert Hole Diameter"],
    ["HSI_M3p5", 4.9 * millimeter, "M3.5 Heat Set Insert Hole Diameter"],
    ["HSI_M4", 5.6 * millimeter, "M4 Heat Set Insert Hole Diameter"],
    ["HSI_M5", 6.5 * millimeter, "M5 Heat Set Insert Hole Diameter"],
    ["HSI_M6", 8 * millimeter, "M6 Heat Set Insert Hole Diameter"]
];
