namespace DocumentLink.Core.Revit;

public enum Discipline { All, Architecture, Structure, Mechanical, Electrical, Plumbing, Infrastructure }

/// <summary>
/// Static map BuiltInCategory name → discipline for the Categories filter (07_UI_V2 §4).
/// Works on the "OST_…" name so it needs no Revit API call. Tags follow their element (OST_DuctTags → Mechanical).
/// Categories that fit no rule (Generic Models, Text Notes, Dimensions, …) are shown under every discipline.
/// </summary>
public static class Disciplines
{
    // Ordered: the first matching prefix wins, so the more specific prefixes come first.
    private static readonly (string Prefix, Discipline Discipline)[] Rules =
    {
        ("OST_FabricationDuct", Discipline.Mechanical),
        ("OST_FabricationHanger", Discipline.Mechanical),
        ("OST_FabricationPipe", Discipline.Plumbing),
        ("OST_FabricationContainment", Discipline.Electrical),

        ("OST_Structural", Discipline.Structure),
        ("OST_StructConnection", Discipline.Structure),
        ("OST_Rebar", Discipline.Structure),
        ("OST_AreaRein", Discipline.Structure),
        ("OST_PathRein", Discipline.Structure),
        ("OST_Fabric", Discipline.Structure),
        ("OST_Coupler", Discipline.Structure),
        ("OST_AnalyticalMember", Discipline.Structure),
        ("OST_AnalyticalPanel", Discipline.Structure),
        ("OST_Load", Discipline.Structure),

        ("OST_Duct", Discipline.Mechanical),
        ("OST_FlexDuct", Discipline.Mechanical),
        ("OST_MechanicalEquipment", Discipline.Mechanical),
        ("OST_HVAC", Discipline.Mechanical),
        ("OST_MEPSpace", Discipline.Mechanical),
        ("OST_Zone", Discipline.Mechanical),

        ("OST_Pipe", Discipline.Plumbing),
        ("OST_FlexPipe", Discipline.Plumbing),
        ("OST_PlumbingFixture", Discipline.Plumbing),
        ("OST_PlumbingEquipment", Discipline.Plumbing),
        ("OST_Sprinkler", Discipline.Plumbing),
        ("OST_FireProtection", Discipline.Plumbing),

        ("OST_Electrical", Discipline.Electrical),
        ("OST_Lighting", Discipline.Electrical),
        ("OST_Cable", Discipline.Electrical),
        ("OST_Conduit", Discipline.Electrical),
        ("OST_Wire", Discipline.Electrical),
        ("OST_Communication", Discipline.Electrical),
        ("OST_DataDevice", Discipline.Electrical),
        ("OST_FireAlarm", Discipline.Electrical),
        ("OST_NurseCall", Discipline.Electrical),
        ("OST_Security", Discipline.Electrical),
        ("OST_Telephone", Discipline.Electrical),
        ("OST_AudioVisual", Discipline.Electrical),
        ("OST_Switch", Discipline.Electrical),
        ("OST_Panel", Discipline.Electrical),

        ("OST_Bridge", Discipline.Infrastructure),
        ("OST_Abutment", Discipline.Infrastructure),
        ("OST_Pier", Discipline.Infrastructure),
        ("OST_ExpansionJoint", Discipline.Infrastructure),
        ("OST_VibrationManagement", Discipline.Infrastructure),
        ("OST_Alignment", Discipline.Infrastructure),
        ("OST_Road", Discipline.Infrastructure),

        ("OST_Wall", Discipline.Architecture),
        ("OST_CurtainWall", Discipline.Architecture),
        ("OST_Curta", Discipline.Architecture),
        ("OST_Door", Discipline.Architecture),
        ("OST_Window", Discipline.Architecture),
        ("OST_Floor", Discipline.Architecture),
        ("OST_Roof", Discipline.Architecture),
        ("OST_Ceiling", Discipline.Architecture),
        ("OST_Stair", Discipline.Architecture),
        ("OST_Railing", Discipline.Architecture),
        ("OST_Ramp", Discipline.Architecture),
        ("OST_Column", Discipline.Architecture),
        ("OST_Furniture", Discipline.Architecture),
        ("OST_Casework", Discipline.Architecture),
        ("OST_Room", Discipline.Architecture),
        ("OST_Area", Discipline.Architecture),
        ("OST_Site", Discipline.Architecture),
        ("OST_Topo", Discipline.Architecture),
        ("OST_Parking", Discipline.Architecture),
        ("OST_Planting", Discipline.Architecture),
        ("OST_Entourage", Discipline.Architecture),
        ("OST_Hardscape", Discipline.Architecture),
        ("OST_SpecialityEquipment", Discipline.Architecture),
        ("OST_FoodServiceEquipment", Discipline.Architecture),
        ("OST_MedicalEquipment", Discipline.Architecture),
        ("OST_Signage", Discipline.Architecture),
        ("OST_VerticalCirculation", Discipline.Architecture),
        ("OST_TemporaryStructure", Discipline.Architecture),
    };

    /// <summary>The discipline of a BuiltInCategory name, or null when it belongs to all disciplines.</summary>
    public static Discipline? Of(string builtInCategoryName)
    {
        foreach (var (prefix, discipline) in Rules)
            if (builtInCategoryName.StartsWith(prefix, StringComparison.Ordinal)) return discipline;
        return null;
    }

    public static bool Matches(string builtInCategoryName, Discipline filter) =>
        filter == Discipline.All || Of(builtInCategoryName) is not { } d || d == filter;
}
