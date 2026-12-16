FeatureScript 3044;
import(path : "onshape/std/geometry.fs", version : "3044.0");

//ImageNamespace::import(path : "f948b7418338508f83e16de9", version : "16664cd396a8d2389ca3c60a");


//icon::import(path : "511bc593ab9f1b436ceab435", version : "1d1fd0c07f500deedde5eb76");

//Featurescript derived from Joshua Wang's Configurable Parts Featurescripts: https://cad.onshape.com/documents/b273b67c06b86b78b01b6f3a/v/56fb8fa8d7d90b925d8d9775/e/2fd838311a32255a728a8449
//NOTE: Chain generation was removed. This feature is now belt-only. The exported
//feature name "BeltChainGen" was intentionally left unchanged so existing documents
//that already reference this feature type continue to resolve correctly.
//
//Route by:
//  - Pulleys: pick each pulley's pitch circle in clockwise order (the original behaviour).
//  - Sketch edges: pick a closed loop of sketch lines and arcs that is the belt's pitch line
//    (lines tangent to the pulleys' pitch circles). The teeth go on the inside of the loop.
export enum beltType
{
    annotation { "Name" : "HTD 5mm" }
    HTD5,
    annotation { "Name" : "GT2 3mm" }
    GT2_3,
    annotation { "Name" : "RT25" }
    RT25
}

export enum BeltRouteMode
{
    annotation { "Name" : "Pulleys" }
    PULLEYS,
    annotation { "Name" : "Sketch edges" }
    SKETCH_EDGES
}

const beltDims = {
        beltType.HTD5 : {
            d1 : 1.16 * millimeter,
            d2 : 0.57 * millimeter,
            d2_nt : 2.08 * millimeter,
            d3 : 1.16 * millimeter,
            r1 : 1.49 * millimeter,
            r2 : 0.42 * millimeter,
            pitch : 5 * millimeter,
            name : "5M" },
        beltType.GT2_3 : {
            d1 : 0.81 * millimeter,
            d2 : 0.38 * millimeter,
            d2_nt : 1.22 * millimeter,
            d3 : 0.73 * millimeter,
            r1 : 0.87 * millimeter,
            r2 : 0.26 * millimeter,
            pitch : 3 * millimeter,
            name : "3M" },
        beltType.RT25 : {
            d1 : 0.7112 * millimeter,
            d2 : 0.5588 * millimeter,
            d2_nt : 2.413 * millimeter,
            d3 : 1.09 * millimeter,
            r1 : 1.8 * millimeter,
            r2 : 0.529082 * millimeter,
            pitch : 6.35 * millimeter,
            name : "RT25" }
    };

/**
 * The feature name starts with WARNING when the belt is longer or shorter than its path by more than
 * this. Belts sized with ReCalc's center distances are usually within a few hundredths of a
 * millimetre (its formula is approximate), so this flags only real rounding.
 */
const ROUNDING_WARNING_LENGTH = 0.05 * millimeter;

/** Route edges meeting at a sharper angle than this are not tangent. */
const ROUTE_TANGENT_TOLERANCE = 0.5 * degree;


annotation { "Feature Type Name" : "OrbitBeltGen", "Feature Name Template" : "#_name",
        "Feature Type Description" : "Creates a belt. Developed by Jonathan Mi & Andrew Card and derived from Joshua Wang's Configurable Parts Featurescripts. For more information, see https://www.frcdesign.org/resources/featurescripts/"}

export const BeltChainGen = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Pitch", "UIHint" : UIHint.SHOW_LABEL, "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE] }
        definition.pitch is beltType;

        //RT25 belts only come in 1/2in width and no double side
        if (definition.pitch != beltType.RT25)
        {
            annotation { "Name" : "Double-Sided", "Default" : false }
            definition.d is boolean;

            annotation { "Name" : "Width", "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE] }
            isLength(definition.width, { (millimeter) : [0, 9, 10000] } as LengthBoundSpec);
        }

        annotation { "Name" : "Maximum Pitch Length Deviation","Default":0.2, "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE] }
        isLength(definition.maxPitchLengthDeviation, { (millimeter) : [0, 5, 10000] } as LengthBoundSpec);

        annotation { "Name" : "Generate Teeth", "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE] }
        definition.teeth is boolean;

        annotation { "Name" : "Reference Plane", "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 } //
        definition.refPlane is Query;

        annotation { "Name" : "Route by", "UIHint" : [UIHint.HORIZONTAL_ENUM, UIHint.REMEMBER_PREVIOUS_VALUE],
                    "Description" : "Pulleys: pick each pulley circle. Sketch edges: pick a closed loop of sketch lines and arcs drawn on the belt's pitch line." }
        definition.routeMode is BeltRouteMode;

        if (definition.routeMode == BeltRouteMode.SKETCH_EDGES)
        {
            annotation { "Name" : "Route edges",
                        "Filter" : EntityType.EDGE && SketchObject.YES && (GeometryType.LINE || GeometryType.ARC),
                        "Description" : "A closed loop of tangent sketch lines and arcs on the belt's pitch line. Teeth go on the inside of the loop." }
            definition.routeEdges is Query;
        }
        else
        {
            annotation { "Name" : "Guides (Clockwise Order)", "Item name" : "Guide", "Driven query" : "c", "Item label template" : "#c" }
            definition.guides is array;
            for (var guide in definition.guides)
            {
                annotation { "Name" : "Circle", "Filter" : GeometryType.CIRCLE && SketchObject.YES, "MaxNumberOfPicks" : 1 }
                guide.c is Query;

                annotation { "Name" : "Inside / Outside", "Default" : true }
                guide.i is boolean;

                if (definition.d || guide.i) //tooth/round option is NOT possible for a pulley on the outside of a single sided belt.
                {
                    annotation { "Name" : "Toothed / Round", "Default" : true }
                    guide.t is boolean;
                }

            }
        }
        annotation { "Name" : "Mate Connectors", "Default" : false, "UIHint" : [UIHint.REMEMBER_PREVIOUS_VALUE] }
        definition.m is boolean;
    }
    {
        var bd = beltDims[definition.pitch];
        var d = definition.d;
        var w = definition.width;

        if (definition.pitch == beltType.RT25)
        {
            d = false;
            w = 0.5 * inch;
        }

        var d1 = bd.d1;

        //inside thickness of belt depends on if teeth or no teeth (bandaid fix wahhhhhh)
        var d2 = bd.d2;
        if (!definition.teeth)
        {
            d2 += bd.d2_nt;
        }

        var d3 = bd.d3;
        var r1 = bd.r1;
        var r2 = bd.r2;
        var beltSize = bd.name;
        var pitch = bd.pitch;

        if (isQueryEmpty(context, definition.refPlane))
        {
            throw regenError("Select a mate connector as the reference plane.", ["refPlane"]);
        }

        //reference plane (to place the belt)
        var p = evPlane(context, { "face" : definition.refPlane });

        var sk = newSketchOnPlane(context, id + "sketch1", { "sketchPlane" : p });
        var pitchLen;     // belt path length on the pitch line
        var nt;           // number of teeth
        var interior;     // 2D point (in p) inside the belt loop, clear of the belt and its teeth
        var gs = [];
        var pSkEntities;
        var routeMates = [];
        var twoPulleys;   // { r1, r2, center } when the belt runs around just two pulleys

        if (definition.routeMode == BeltRouteMode.SKETCH_EDGES)
        {
            const route = drawSketchRoute(context, sk, p, definition.routeEdges, {
                        "inner" : d2,
                        "outer" : d ? d2 : d1,
                        "teeth" : definition.teeth,
                        "doubleSided" : d,
                        "toothDepth" : d3,
                        "toothRadius" : r1,
                        "pitch" : pitch });
            pitchLen = route.length;
            nt = route.toothCount;
            interior = route.interior;
            routeMates = route.mateSystems;
            twoPulleys = route.twoPulleys;
        }
        else
        {
            gs = definition.guides;
            if (size(gs) == 0)
            {
                throw regenError("Add the guides the belt runs around.", ["guides"]);
            }
            if (!gs[0].i)
            {
                throw regenError("First guide must be inside.");
            }

            //plane for checking coplanarness of entries
            pSkEntities = evOwnerSketchPlane(context, { "entity" : gs[0].c });


            //Error Checking

            //Check if guides are coplanar
            var twoIn = false;
            for (var i = 1; i < size(gs); i += 1)
            {
                if (!coplanarPlanes(pSkEntities, evOwnerSketchPlane(context, { "entity" : gs[i].c })))
                {
                    throw regenError("All guides must be coplanar.");
                }
                twoIn ||= gs[i].i;
            }

            //Two guides at minimum
            if (!twoIn)
            {
                throw regenError("There must be at least two inside guides.");
            }

            //Reference plane must be parallel with guide plane
            if (!parallelVectors(p.normal, pSkEntities.normal))
            {
                throw regenError("Reference plane must be parallel with guide entities");
            }



            //begin shit that I don't understand
            var cs = [];
            var rs = [];
            var rs1 = [];
            var rs2 = [];
            for (var g in gs)
            {
                cs = append(cs, worldToPlane(p, evCurveDefinition(context, { "edge" : g.c }).coordSystem.origin));

                var adder = 0 * inch;

                if (!g.t)
                {
                    if (g.i || d)
                    {
                        adder += d2;
                        if (definition.teeth)
                        {
                            adder += bd.d2_nt;
                        }
                    }
                }


                rs = append(rs, evCurveDefinition(context, { "edge" : g.c }).radius + (g.i || d ? 0 * meter : d1) + adder);
                rs1 = append(rs1, last(rs) + (g.i ? 1 : -1) * (d ? d2 : d1));
                rs2 = append(rs2, last(rs) + (g.i ? -d2 : d2));
            }
            var angs = [];
            var ps = [];
            var ps1 = [];
            var ps2 = [];
            for (var i = 0; i < size(cs); i += 1)
            {
                var ip = (i + 1) % size(cs);
                var d = cs[ip] - cs[i];
                var a = atan2(d[1], d[0]);
                var a1 = acos((rs[i] - rs[ip]) / norm(d));
                var a2 = acos((rs[i] + rs[ip]) / norm(d));
                if (gs[i].i && gs[ip].i)
                {
                    angs = append(append(angs, a + a1), a + a1);
                    ps = append(ps, cs[i] + rs[i] * vector(cos(a + a1), sin(a + a1)));
                    ps1 = append(ps1, cs[i] + rs1[i] * vector(cos(a + a1), sin(a + a1)));
                    ps2 = append(ps2, cs[i] + rs2[i] * vector(cos(a + a1), sin(a + a1)));
                    ps = append(ps, cs[ip] + rs[ip] * vector(cos(a + a1), sin(a + a1)));
                    ps1 = append(ps1, cs[ip] + rs1[ip] * vector(cos(a + a1), sin(a + a1)));
                    ps2 = append(ps2, cs[ip] + rs2[ip] * vector(cos(a + a1), sin(a + a1)));
                }
                else if (gs[i].i && !gs[ip].i)
                {
                    angs = append(append(angs, a + a2), a + a2 + PI * radian);
                    ps = append(ps, cs[i] + rs[i] * vector(cos(a + a2), sin(a + a2)));
                    ps1 = append(ps1, cs[i] + rs1[i] * vector(cos(a + a2), sin(a + a2)));
                    ps2 = append(ps2, cs[i] + rs2[i] * vector(cos(a + a2), sin(a + a2)));
                    ps = append(ps, cs[ip] - rs[ip] * vector(cos(a + a2), sin(a + a2)));
                    ps1 = append(ps1, cs[ip] - rs1[ip] * vector(cos(a + a2), sin(a + a2)));
                    ps2 = append(ps2, cs[ip] - rs2[ip] * vector(cos(a + a2), sin(a + a2)));
                }
                else if (!gs[i].i && gs[ip].i)
                {
                    angs = append(append(angs, a - a2), a - a2 + PI * radian);
                    ps = append(ps, cs[i] + rs[i] * vector(cos(a - a2), sin(a - a2)));
                    ps1 = append(ps1, cs[i] + rs1[i] * vector(cos(a - a2), sin(a - a2)));
                    ps2 = append(ps2, cs[i] + rs2[i] * vector(cos(a - a2), sin(a - a2)));
                    ps = append(ps, cs[ip] - rs[ip] * vector(cos(a - a2), sin(a - a2)));
                    ps1 = append(ps1, cs[ip] - rs1[ip] * vector(cos(a - a2), sin(a - a2)));
                    ps2 = append(ps2, cs[ip] - rs2[ip] * vector(cos(a - a2), sin(a - a2)));
                }
                else
                {
                    angs = append(append(angs, a - a1), a - a1);
                    ps = append(ps, cs[i] + rs[i] * vector(cos(a - a1), sin(a - a1)));
                    ps1 = append(ps1, cs[i] + rs1[i] * vector(cos(a - a1), sin(a - a1)));
                    ps2 = append(ps2, cs[i] + rs2[i] * vector(cos(a - a1), sin(a - a1)));
                    ps = append(ps, cs[ip] + rs[ip] * vector(cos(a - a1), sin(a - a1)));
                    ps1 = append(ps1, cs[ip] + rs1[ip] * vector(cos(a - a1), sin(a - a1)));
                    ps2 = append(ps2, cs[ip] + rs2[ip] * vector(cos(a - a1), sin(a - a1)));
                }
            }

            //Create the sketch i think
            angs = append(subArray(angs, 1, size(angs)), angs[0]);
            var ls = [0 * meter];
            for (var i = 0; i < size(cs); i += 1)
            {
                skLineSegment(sk, "1l" ~ i, { "start" : ps1[2 * i], "end" : ps1[2 * i + 1] });
                skLineSegment(sk, "2l" ~ i, { "start" : ps2[2 * i], "end" : ps2[2 * i + 1] });
                ls = append(ls, last(ls) + norm(ps[2 * i + 1] - ps[2 * i]));
                var ad = (angs[2 * i + 1] - angs[2 * i]) / radian;
                var ip = (i + 1) % size(cs);
                var am = gs[ip].i ? (angs[2 * i + 1] + (PI - ad / 2) % PI * radian) : (angs[2 * i] + (PI + ad / 2) % PI * radian);
                skArc(sk, "1a" ~ i, { "start" : ps1[2 * i + 1], "mid" : cs[ip] + rs1[ip] * vector(cos(am), sin(am)), "end" : ps1[2 * ip] });
                skArc(sk, "2a" ~ i, { "start" : ps2[2 * i + 1], "mid" : cs[ip] + rs2[ip] * vector(cos(am), sin(am)), "end" : ps2[2 * ip] });
                ls = append(ls, last(ls) + rs[ip] * (gs[ip].i ? (2 * PI - ad) % (2 * PI) : (2 * PI + ad) % (2 * PI)));
            }

            pitchLen = last(ls);
            nt = beltToothCount(pitchLen, pitch);
            interior = cs[0];
            if (size(cs) == 2)
            {
                twoPulleys = { "r1" : rs[0], "r2" : rs[1], "center" : norm(cs[1] - cs[0]) };
            }

            //Extrude Teeth
            if (definition.teeth)
            {
                for (var i = 0; i < nt; i += 1)
                {
                    for (var j = 0; j < size(ps); j += 1)
                    {
                        if (i * last(ls) / nt < ls[j + 1])
                        {
                            var jp = floor((j + 1) / 2) % size(cs);
                            if (j % 2 == 0)
                            {
                                var v = normalize(ps[j + 1] - ps[j]);
                                skCircle(sk, "1c" ~ i, { "center" : cs[jp] + (ps[j] - cs[jp]) * (1 + (gs[jp].i ? -d3 : d3) / rs[jp]) + v * (i * last(ls) / nt - ls[j]), "radius" : r1 });
                                if (d)
                                {
                                    skCircle(sk, "2c" ~ i, { "center" : cs[jp] + (ps[j] - cs[jp]) * (1 + (gs[jp].i ? d3 : -d3) / rs[jp]) + v * (i * last(ls) / nt - ls[j]), "radius" : r1 });
                                }

                            }
                            else
                            {
                                var a = angs[j - 1] + (i * last(ls) / nt - ls[j]) * (gs[jp].i ? -1 : 1) * radian / rs[jp];
                                skCircle(sk, "1c" ~ i, { "center" : cs[jp] + (rs[jp] + (gs[jp].i ? -d3 : d3)) * vector(cos(a), sin(a)), "radius" : r1 });
                                if (d)
                                {
                                    skCircle(sk, "2c" ~ i, { "center" : cs[jp] + (rs[jp] + (gs[jp].i ? d3 : -d3)) * vector(cos(a), sin(a)), "radius" : r1 });
                                }
                            }
                            break;
                        }
                    }
                }
            }
        }

        //rounding to a whole number of teeth: the belt's length, and for two pulleys the center distance that fits it
        const beltLength = nt * pitch;
        const roundedCenter = twoPulleys == undefined ? undefined : twoPulleyCenter(twoPulleys.r1, twoPulleys.r2, beltLength, twoPulleys.center);

        //show the pitch length, and what rounding to a whole number of teeth changes, in a pop up box
        reportFeatureInfo(context, id, beltRoundingInfo(pitchLen, nt, pitch, twoPulleys, roundedCenter));

        skSolve(sk);
        var skq = qSubtraction(qSketchRegion(id + "sketch1"), qContainsPoint(qSketchRegion(id + "sketch1"), planeToWorld(p, interior)));

        //extrude belt
        opExtrude(context, id + "extrude1", { "entities" : skq, "direction" : p.normal, "endBound" : BoundingType.BLIND, "endDepth" : w / 2, "startBound" : BoundingType.BLIND, "startDepth" : w / 2 });

        //set feature name
        var pitchLength is string = "";
        if (definition.pitch == beltType.RT25) //display RT belt pitch in inch
        {
            pitchLength = roundToPrecision((pitchLen / inch), 2) ~ "in";
        }
        else
        {
            pitchLength = roundToPrecision((pitchLen / millimeter), 2) ~ "mm";
        }
        var featureName is string = "";
        if (d) //display DS for double sided belt
        {
            featureName = nt ~ "T " ~ beltSize ~ " DS Belt - " ~ pitchLength;
        }
        else
        {
            featureName = nt ~ "T " ~ beltSize ~ " Belt - " ~ pitchLength;
        }

        //Rounded to a whole number of teeth by more than ROUNDING_WARNING_LENGTH: say so in the name,
        //with how much the belt is longer or shorter than the path and, for two pulleys, the center
        //distance that fits the belt and how far it is from the current one.
        if (abs(beltLength - pitchLen) > ROUNDING_WARNING_LENGTH)
        {
            featureName = "WARNING " ~ featureName ~ " path, belt " ~ signedMmText(beltLength - pitchLen, 2) ~ "mm";
            if (roundedCenter != undefined)
            {
                featureName = featureName ~ ", CD " ~ mmText(roundedCenter, 2) ~ "mm (" ~ signedMmText(roundedCenter - twoPulleys.center, 2) ~ "mm)";
            }
        }

        //Pitch Length deviation check: compares the raw calculated pitch length
        //(pitchLen, the exact belt path length before rounding to a whole number of
        //teeth) against the pitch length of the closest-fitting belt with a whole
        //number of teeth (nt * pitch, the same nt used to build the descriptive name
        //above). If that deviation (in either direction) exceeds the user-specified
        //maximum, the feature name is replaced with "XXX" instead of the normal
        //descriptive name. Nothing about the belt geometry itself is changed by this
        //check.
        var pitchLengthDeviation = abs(pitchLen - beltLength);
        if (pitchLengthDeviation > definition.maxPitchLengthDeviation)
        {
            featureName = "XXX";
        }

        setFeatureComputedParameter(context, id, {
                    "name" : "_name",
                    "value" : featureName
                });

        //set part properties
        var partName is string = "";
        if (definition.pitch == beltType.RT25)
        {
            partName = nt ~ "T " ~ beltSize ~ " " ~ roundToPrecision((w / inch), 1) ~ "in Wide Belt";
        }
        else
        {
            if (d)
            {
                partName = nt ~ "T " ~ beltSize ~ " " ~ roundToPrecision((w / millimeter), 1) ~ "mm Wide DS Belt";
            }
            else
            {
                partName = nt ~ "T " ~ beltSize ~ " " ~ roundToPrecision((w / millimeter), 1) ~ "mm Wide Belt";
            }
        }

        setProperty(context, { "entities" : qCreatedBy(id + "extrude1", EntityType.BODY), "propertyType" : PropertyType.NAME, "value" : partName });

        setProperty(context, { "entities" : qCreatedBy(id + "extrude1", EntityType.BODY), "propertyType" : PropertyType.APPEARANCE, "value" : color(0.2, 0.2, 0.2) });

        setProperty(context, { "entities" : qCreatedBy(id + "extrude1", EntityType.BODY), "propertyType" : PropertyType.MATERIAL,
                    "value" : material("Neoprene", 1.5 * gram / centimeter ^ 3) });
        opDeleteBodies(context, id + "delete1", { "entities" : qCreatedBy(id + "sketch1") });
        var cq = qCreatedBy(id + "extrude1", EntityType.BODY);

        //Fillet the teeth
        if (definition.teeth)
        {
            var eq = qParallelEdges(qCreatedBy(id + "extrude1", EntityType.EDGE), p.normal);
            opFillet(context, id + "fillet1", { "entities" : eq, "radius" : r2 });
        }


        //optionally show mate connectors
        if (definition.m)
        {
            var mq = qCreatedBy(id + "extrude1", EntityType.BODY);
            if (definition.routeMode == BeltRouteMode.SKETCH_EDGES)
            {
                //one at the centre of each arc of the route, on the reference plane
                for (var i = 0; i < size(routeMates); i += 1)
                {
                    opMateConnector(context, id + ("mate" ~ i), { "coordSystem" : routeMates[i], "owner" : mq });
                }
            }
            else
            {
                //calculate the plane offset (most scuffed code ever)
                var vectorBetweenPlanes = vector(p.origin - pSkEntities.origin);
                var planeOffset = dot(vectorBetweenPlanes, p.normal);

                for (var i = 0; i < size(gs); i += 1)
                {
                    opMateConnector(context, id + ("mate" ~ i), { "coordSystem" : evCurveDefinition(context, { "edge" : gs[i].c }).coordSystem, "owner" : mq });
                    opTransform(context, id + ("transform" ~ i), {
                                "bodies" : qCreatedBy(id + ("mate" ~ i), EntityType.BODY),
                                "transform" : transform(evMateConnector(context, { "mateConnector" : definition.refPlane }).zAxis * planeOffset)
                            });

                }
            }
        }
    });

/**
 * Whole number of teeth for a belt path of this pitch length: the nearest belt.
 * (It used to round up unless the path was within 0.1 tooth of a whole tooth, so a 115.13-tooth
 * path became a 116T belt 4.4 mm too long instead of a 115T belt 0.6 mm short.)
 */
function beltToothCount(pitchLen is ValueWithUnits, pitch is ValueWithUnits) returns number
{
    return round(pitchLen / pitch);
}

/**
 * Info box text: the pitch length, and when it isn't a whole number of teeth, the belt it was
 * rounded to and how much longer or shorter that belt is. For a two-pulley belt it also gives
 * `center`, the center distance that fits that belt exactly, and how far that is from the current one.
 */
function beltRoundingInfo(pitchLen is ValueWithUnits, nt is number, pitch is ValueWithUnits, twoPulleys, center) returns string
{
    const beltLength = nt * pitch;
    var info = "Pitch Length: " ~ mmText(pitchLen, 3) ~ " mm";
    if (abs(beltLength - pitchLen) < 0.0005 * millimeter)
    {
        return info ~ " = " ~ nt ~ "T belt, no rounding.";
    }
    info = info ~ " = " ~ roundToPrecision(pitchLen / pitch, 2) ~ " teeth, rounded to " ~ nt ~ "T: belt "
        ~ mmText(beltLength, 3) ~ " mm (" ~ signedMmText(beltLength - pitchLen, 3) ~ " mm).";
    if (twoPulleys == undefined)
    {
        return info ~ " Center distance change is only shown for two-pulley belts.";
    }
    if (center == undefined)
    {
        return info ~ " No center distance fits a " ~ nt ~ "T belt.";
    }
    return info ~ " Center distance for " ~ nt ~ "T: " ~ mmText(center, 3) ~ " mm ("
        ~ signedMmText(center - twoPulleys.center, 3) ~ " mm from " ~ mmText(twoPulleys.center, 3) ~ " mm).";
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

/** A world direction as a unit 2D vector in the plane's coordinates. */
function planeDirection(p is Plane, direction is Vector) returns Vector
{
    return normalize(vector(dot(direction, p.x), dot(direction, yAxis(p))));
}

/** Unit 2D normal pointing to the inside of the loop, for a 2D direction along the loop. */
function inwardNormal(direction is Vector, turn is number) returns Vector
{
    return turn * vector(-direction[1], direction[0]);
}

/**
 * Draws the belt into `sk` for a route picked as a closed loop of sketch lines and arcs that is
 * the belt's pitch line. The belt runs `belt.outer` outside and `belt.inner` inside the loop; teeth
 * (and the back teeth of a double-sided belt) are circles centred `belt.toothDepth` from it.
 *
 * Returns the pitch length, the tooth count, a 2D point inside the loop clear of the belt and its
 * teeth (to leave that sketch region out), and a coordinate system on `p` at each arc's centre.
 */
function drawSketchRoute(context is Context, sk is Sketch, p is Plane, routeEdges is Query, belt is map) returns map
{
    if (isQueryEmpty(context, routeEdges))
    {
        throw regenError("Select the closed loop of sketch lines and arcs the belt follows.", ["routeEdges"]);
    }

    var route;
    try silent
    {
        route = constructPath(context, routeEdges);
    }
    if (route == undefined || !route.closed || size(route.edges) < 2)
    {
        throw regenError("Route edges must form one closed loop of lines and arcs.", ["routeEdges"], routeEdges);
    }

    const routePlane = evOwnerSketchPlane(context, { "entity" : route.edges[0] });
    for (var edge in route.edges)
    {
        if (!coplanarPlanes(routePlane, evOwnerSketchPlane(context, { "entity" : edge })))
        {
            throw regenError("All route edges must be in the same sketch plane.", ["routeEdges"], edge);
        }
    }
    if (!parallelVectors(p.normal, routePlane.normal))
    {
        throw regenError("Reference plane must be parallel with the route sketch.", ["refPlane", "routeEdges"]);
    }

    // Each edge in loop order: start / middle / end points and directions along the loop (2D in p).
    const n = size(route.edges);
    var edges = [];
    var length = 0 * meter;
    for (var k = 0; k < n; k += 1)
    {
        const edge = route.edges[k];
        const curve = evCurveDefinition(context, { "edge" : edge });
        if (!(curve is Line) && !(curve is Circle))
        {
            throw regenError("Route edges must be lines or arcs.", ["routeEdges"], edge);
        }
        const flipped = route.flipped[k];
        const lines = evEdgeTangentLines(context, {
                    "edge" : edge,
                    "parameters" : flipped ? [1, 0.5, 0] : [0, 0.5, 1],
                    "arcLengthParameterization" : true });
        var points = [];
        var dirs = [];
        for (var line in lines)
        {
            points = append(points, worldToPlane(p, line.origin));
            dirs = append(dirs, (flipped ? -1 : 1) * planeDirection(p, line.direction));
        }
        const edgeLength = evLength(context, { "entities" : edge });
        if (curve is Circle && curve.radius <= max(belt.inner, belt.outer))
        {
            throw regenError("A route arc is smaller than the belt is thick.", ["routeEdges"], edge);
        }
        edges = append(edges, {
                    "query" : edge,
                    "flipped" : flipped,
                    "isArc" : curve is Circle,
                    "coordSystem" : curve is Circle ? curve.coordSystem : undefined,
                    "radius" : curve is Circle ? curve.radius : undefined,
                    "points" : points,
                    "dirs" : dirs,
                    "start" : length,
                    "length" : edgeLength });
        length += edgeLength;
    }

    // The belt must run smoothly from edge to edge.
    for (var k = 0; k < n; k += 1)
    {
        if (dot(edges[k].dirs[2], edges[(k + 1) % n].dirs[0]) < cos(ROUTE_TANGENT_TOLERANCE))
        {
            throw regenError("Route edges must be tangent where they meet: draw the lines tangent to the arcs.", ["routeEdges"],
                qUnion([edges[k].query, edges[(k + 1) % n].query]));
        }
    }

    // Loop direction from the signed area of its start and middle points: +1 counter-clockwise in p.
    var polygon = [];
    for (var e in edges)
    {
        polygon = concatenateArrays([polygon, [e.points[0], e.points[1]]]);
    }
    var area = 0 * meter ^ 2;
    for (var k = 0; k < size(polygon); k += 1)
    {
        const a = polygon[k];
        const b = polygon[(k + 1) % size(polygon)];
        area += a[0] * b[1] - b[0] * a[1];
    }
    const turn = area > 0 * meter ^ 2 ? 1 : -1;

    // Belt outline: each edge offset outward and inward. Ends use the next edge's start so joints match.
    for (var k = 0; k < n; k += 1)
    {
        const e = edges[k];
        const next = edges[(k + 1) % n];
        const startNormal = inwardNormal(e.dirs[0], turn);
        const midNormal = inwardNormal(e.dirs[1], turn);
        const endNormal = inwardNormal(next.dirs[0], turn);
        for (var side in [{ "name" : "1e", "offset" : -belt.outer }, { "name" : "2e", "offset" : belt.inner }])
        {
            const start = e.points[0] + side.offset * startNormal;
            const end = next.points[0] + side.offset * endNormal;
            if (e.isArc)
            {
                skArc(sk, side.name ~ k, { "start" : start, "mid" : e.points[1] + side.offset * midNormal, "end" : end });
            }
            else
            {
                skLineSegment(sk, side.name ~ k, { "start" : start, "end" : end });
            }
        }
    }

    const toothCount = beltToothCount(length, belt.pitch);

    // Teeth, evenly spaced along the loop from its first point.
    if (belt.teeth)
    {
        var tooth = 0;
        for (var e in edges)
        {
            var params = [];
            var ids = [];
            while (tooth < toothCount && tooth * length / toothCount < e.start + e.length)
            {
                const along = (tooth * length / toothCount - e.start) / e.length;
                params = append(params, e.flipped ? 1 - along : along);
                ids = append(ids, tooth);
                tooth += 1;
            }
            if (size(params) == 0)
            {
                continue;
            }
            const lines = evEdgeTangentLines(context, { "edge" : e.query, "parameters" : params, "arcLengthParameterization" : true });
            for (var j = 0; j < size(lines); j += 1)
            {
                const point = worldToPlane(p, lines[j].origin);
                const normal = inwardNormal((e.flipped ? -1 : 1) * planeDirection(p, lines[j].direction), turn);
                skCircle(sk, "1c" ~ ids[j], { "center" : point + belt.toothDepth * normal, "radius" : belt.toothRadius });
                if (belt.doubleSided)
                {
                    skCircle(sk, "2c" ~ ids[j], { "center" : point - belt.toothDepth * normal, "radius" : belt.toothRadius });
                }
            }
        }
    }

    // A point inside the loop past the belt and the tooth tips, at the middle of the longest edge.
    var longest = edges[0];
    for (var e in edges)
    {
        if (e.length > longest.length)
        {
            longest = e;
        }
    }
    const reach = 1.5 * max(belt.inner, belt.teeth ? belt.toothDepth + belt.toothRadius : belt.inner);
    const interior = longest.points[1] + reach * inwardNormal(longest.dirs[1], turn);

    // Mate connector frames: each arc's centre projected onto the reference plane (one per centre).
    var mateSystems = [];
    for (var e in edges)
    {
        if (!e.isArc)
        {
            continue;
        }
        const origin = project(p, e.coordSystem.origin);
        var seen = false;
        for (var system in mateSystems)
        {
            seen = seen || tolerantEquals(system.origin, origin);
        }
        if (!seen)
        {
            mateSystems = append(mateSystems, coordSystem(origin, e.coordSystem.xAxis, e.coordSystem.zAxis));
        }
    }

    // Two arcs and two lines: a two-pulley belt, so the info box can give the center distance.
    var arcs = [];
    for (var e in edges)
    {
        if (e.isArc)
        {
            arcs = append(arcs, e);
        }
    }
    var twoPulleys;
    if (n == 4 && size(arcs) == 2)
    {
        twoPulleys = { "r1" : arcs[0].radius, "r2" : arcs[1].radius,
                "center" : norm(arcs[1].coordSystem.origin - arcs[0].coordSystem.origin) };
    }

    return {
            "length" : length,
            "toothCount" : toothCount,
            "interior" : interior,
            "mateSystems" : mateSystems,
            "twoPulleys" : twoPulleys };
}
