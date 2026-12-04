/* RAGEFORGE - Field Names */

using System.Collections.Frozen;
using System.Globalization;

namespace RageForge.Gta6.World;

public static class FieldNames
{
    private static readonly string[] Known =
    [
        "Name", "name", "Entries", "Options", "Condition", "Slot", "Element", "Mods", "Mod", "WeaponType", "Features", "Spec", "Expressions", "Expression",
        "WeatheringLevel", "ElementSlot", "Surface", "Model", "Type", "Value", "Index", "Weight", "Probability", "Parent", "Parents", "Tags", "Required", "Blocked",
        "gameName", "modelName", "handlingId", "txdName", "audioNameHash", "layout", "wheelType", "wheelScale", "wheelScaleRear", "lodDistances", "HDTextureDist",
        "type", "plateType", "dashboardType", "vehicleClass", "frequency", "flags", "colour", "paintHash", "paintType", "defaultPaintType", "group", "priority",
        "metalLow", "metalHigh", "roughnessLow", "roughnessHigh", "sunBleachScreen", "albedoMultiply", "albedoScreen", "primerType", "detailMapsHash",
        "materialPresets", "wearPresets", "ageWearHash", "useClearCoat", "clearCoatIntensity", "clearCoatRoughness", "useFlakes", "flakeCoverage", "flakeSize",
        "flakeOrientation", "useAnisotropy", "anisotropyIntensity", "useSpecularColor", "overrideBaseCoatRoughness", "baseCoatRoughness", "useEmissive", "filmIOR",
        "filmThickness", "sheenIntensity", "sheenFade", "sheenReflectance", "presetTags", "texture", "Location", "Size", "Position", "Rotation", "Scale",
        "handlingName", "fMass", "fInitialDragCoeff", "fDownforceModifier", "fPercentSubmerged", "vecCentreOfMassOffset", "vecInertiaMultiplier", "fDriveBiasFront",
        "nInitialDriveGears", "fInitialDriveForce", "fDriveInertia", "fClutchChangeRateScaleUpShift", "fClutchChangeRateScaleDownShift", "fInitialDriveMaxFlatVel",
        "fBrakeForce", "fBrakeBiasFront", "fHandBrakeForce", "fSteeringLock", "fTractionCurveMax", "fTractionCurveMin", "fTractionCurveLateral",
        "fTractionSpringDeltaMax", "fLowSpeedTractionLossMult", "fCamberStiffnesss", "fTractionBiasFront", "fTractionLossMult", "fSuspensionForce",
        "fSuspensionCompDamp", "fSuspensionReboundDamp", "fSuspensionUpperLimit", "fSuspensionLowerLimit", "fSuspensionRaise", "fSuspensionBiasFront",
        "fAntiRollBarForce", "fAntiRollBarBiasFront", "fRollCentreHeightFront", "fRollCentreHeightRear", "fCollisionDamageMult", "fWeaponDamageMult",
        "fDeformationDamageMult", "fEngineDamageMult", "fPetrolTankVolume", "fOilVolume", "fSeatOffsetDistX", "fSeatOffsetDistY", "fSeatOffsetDistZ",
        "nMonetaryValue", "strModelFlags", "strHandlingFlags", "strDamageFlags", "AIHandling", "fGearRatios", "fThrust", "fThrustFallOff", "fThrustVectoring",
        "fYawMult", "fYawStabilise", "fSideSlipMult", "fRollMult", "fRollStabilise", "fPitchMult", "fPitchStabilise", "fFormLiftMult", "fAttackLiftMult",
        "fAttackDiveMult", "fGearDownDragV", "fGearDownLiftMult", "fWindMult", "fMoveRes", "vecTurnRes", "vecSpeedRes", "fGearDoorFrontOpen", "fGearDoorRearOpen",
        "fGearDoorRearOpen2", "fGearDoorRearMOpen", "fTurbulenceMagnitudeMax", "fTurbulenceForceMulti", "fLiftMult", "fBoostMaxSpeed", "fBoostAcceleration",
        "fMaxRpm", "fIdleRpm", "fRedlineRpm", "fTorque", "fMaxTorque", "fTopSpeed", "fGripMult", "fTyreGrip", "fTyreRadius", "fRimRadius", "fWheelWidth",
        "fMaxBrakeTorque", "fMaxHandBrakeTorque", "fFrictionMult", "fDragMult", "fLeanFwdCOMMult", "fLeanFwdForceMult", "fLeanBakCOMMult", "fLeanBakForceMult",
        "fMaxBankAngle", "fFullAnimAngle", "fDesLeanReturnFrac", "fStickLeanMult", "fBrakingStabilityMult", "fInAirSteerMult", "fWheelieBalancePoint",
        "fStoppieBalancePoint", "fWheelieSteerCurve", "fRearBalanceMult", "fFrontBalanceMult", "fBikeGroundSideFrictionMult", "fBikeWheelGroundSideFrictionMult",
        "fBikeOnStandLeanAngle", "fBikeOnStandSteerAngle", "fJumpForce", "fBoxFrontMult", "fBoxRearMult", "fBoxSideMult", "fSampleTop", "fSampleBottom",
        "fAquaplaneForce", "fAquaplanePushWaterMult", "fAquaplanePushWaterCap", "fAquaplanePushWaterApply", "fRudderForce", "fRudderOffsetSubmerge",
        "fRudderOffsetForce", "fRudderOffsetForceZMult", "fWaveAudioMult", "fLook_L_R_CamHeight", "fDragCoefficient", "fKeelSphereSize", "fPropRadius",
        "fLowLodAngOffset", "fLowLodDraughtOffset", "fImpellerOffset", "fImpellerForceMult", "fDinghySphereBuoyConst", "fProwRaiseMult", "fDeepWaterSampleBuoyancyMult",
        "fTransmissionMultiplier", "fTractionMultiplier", "fPetrolConsumptionRate", "uWeaponHash", "WeaponBoneIndices",
        "slots", "options", "mod", "probability", "slot", "sticker", "layout", "usage", "Indices", "TranslationX", "TranslationY", "ScaleX", "ScaleY",
        "AspectRatio", "UVSet", "SizeCategory", "sizeCategory", "minRandomScale", "randomRotation", "colorRed", "colorGreen", "colorBlue", "layer",
        "singleSticker", "preset", "stickerPack", "glassAlpha", "backsideAlpha", "emissiveRed", "emissiveGreen", "emissiveBlue", "retroRed", "retroGreen",
        "retroBlue", "asset", "elements", "parts", "speed", "bone", "steps", "offset", "lamps", "patterns",
        "Bone", "Offset", "Speed", "Lamps", "Steps", "Pattern", "Patterns", "Colour", "Intensity", "Texture", "Font", "Fonts", "Layout", "Format",
    ];

    private static readonly FrozenDictionary<uint, string> Names = Known.Distinct().GroupBy(Hash).ToFrozenDictionary(g => g.Key, g => g.First());

    public static uint Hash(string text)
    {
        uint h = 0;
        foreach (char c in text)
        {
            h += c;
            h += h << 10;
            h ^= h >> 6;
        }
        h += h << 3;
        h ^= h >> 11;
        h += h << 15;
        return h;
    }

    public static string Of(uint hash) => Names.TryGetValue(hash, out var name) ? name : hash.ToString("x8", CultureInfo.InvariantCulture);

    public static bool IsKnown(uint hash) => Names.ContainsKey(hash);
}
