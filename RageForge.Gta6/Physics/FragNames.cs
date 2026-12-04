/* RAGEFORGE - Fragment Physics Names */

namespace RageForge.Gta6.Physics;

public static class FragNames
{
    public static readonly (int Index, string Name, bool Confirmed)[] Tuning =
    [
        (0, "strength", true),
        (1, "force_transmission_up", true),
        (2, "force_transmission_down", true),
        (3, "disappears_when_dead_chance", true),
        (4, "min_damage_force", true),
        (5, "damage_health", true),
        (6, "weapon_health", true),
        (7, "joint_stiffness", true),
        (8, "motor_frequency", true),
        (9, "motor_damping", true),
        (11, "motor_max_torque", true),
        (12, "joint_latch_strength", false),
        (13, "joint_limit_strength", true),
        (14, "joint_limit_elasticity", false),
        (15, "joint_plastic_deflection_speed", false),
        (16, "joint_angle_plastic_deflection", true),
        (17, "melee_scale", true),
        (18, "weapon_scale", true),
        (19, "vehicle_scale", true),
        (20, "ped_scale", true),
        (21, "horse_scale", true),
        (22, "ragdoll_scale", true),
        (23, "explosion_scale", true),
        (24, "object_scale", true),
        (25, "ped_inv_mass_scale", true),
        (26, "horse_inv_mass_scale", false),
        (27, "vehicle_inv_mass_scale", false),
        (33, "weapon_inv_mass_scale", true),
        (34, "ped_melee_inv_mass_scale", true),
        (35, "bike_scale", true),
    ];

    public static readonly (int Word, int Bit, string Name, bool Confirmed)[] GroupFlags =
    [
        (0, 0, "break_when_damaged", true),
        (0, 1, "made_of_glass", false),
        (0, 2, "damage_when_broken", true),
        (0, 3, "doesnt_affect_vehicles", true),
        (0, 8, "break_when_parent_damaged", true),
        (0, 11, "enable_motor", true),
        (0, 12, "damage_around_break", true),
        (0, 14, "disappear_when_broken", true),
        (0, 16, "disable_map_collision_until_break", true),
        (0, 18, "override_vehicle_defaults", false),
        (0, 20, "break_when_walked_over", false),
        (0, 23, "collide_convex_against_ground_or_larger_bounds", false),
        (0, 28, "obliterate_at_high_speed", false),
        (0, 29, "obliterate_at_very_high_speed", false),
        (0, 30, "break_when_tilted", false),
        (1, 0, "fade_with_time", false),
        (1, 3, "collide_convex_against_ground_or_larger_bounds", false),
    ];

    public static readonly (int Bit, string Name, bool Confirmed)[] RootFlags =
    [
        (2, "any_group_flag_13", true),
        (3, "any_group_disable_map_collision_until_break", true),
        (8, "vegetation", false),
        (10, "vehicle", false),
        (16, "has_breakable_groups", false),
        (20, "any_group_joint_angle_plastic_deflection", true),
        (21, "any_group_obliterate_at_high_speed", true),
        (22, "any_group_obliterate_at_very_high_speed", true),
        (23, "any_group_break_when_tilted", true),
        (24, "has_breakable_groups", false),
        (28, "any_group_flag2_1", true),
        (29, "any_group_flag2_2", true),
    ];

    public static readonly (int Bit, string Name, bool Confirmed)[] Layers =
    [
        (1, "map_weapon", true),
        (2, "map_dynamic", false),
        (3, "map_animal", false),
        (4, "map_cover", true),
        (5, "map_vehicle", true),
        (6, "vehicle_not_bvh", true),
        (7, "vehicle_bvh", false),
        (8, "vehicle_box", false),
        (9, "ped", true),
        (10, "ragdoll", false),
        (11, "animal", true),
        (12, "animal_ragdoll", false),
        (13, "object", false),
        (14, "object_env_cloth", false),
        (15, "plant", false),
        (16, "projectile", true),
        (17, "explosion", false),
        (18, "pickup", false),
        (19, "foliage", true),
        (20, "forklift_forks", false),
        (21, "test_weapon", true),
        (22, "test_camera", true),
        (23, "test_ai", true),
        (24, "test_script", false),
        (25, "test_vehicle_wheel", true),
        (26, "glass", false),
        (27, "map_river", true),
        (28, "smoke", false),
        (29, "unsmashed", false),
        (30, "map_stairs", true),
        (31, "map_deep_surface", true),
    ];

    public static string? BoundKind(byte kind) => kind switch
    {
        1 => "capsule",
        3 => "box",
        4 => "geometry",
        5 => "bvh",
        6 => "composite",
        8 => "disc",
        _ => null,
    };

    public static (List<string> Names, List<(int Word, int Bit)> Unnamed) GroupFlagNames(uint[] words)
    {
        var names = new List<string>();
        var rest = new List<(int, int)>();
        for (int w = 0; w < words.Length; w++)
            for (int b = 0; b < 32; b++)
            {
                if ((words[w] >> b & 1) == 0) continue;
                var hit = GroupFlags.FirstOrDefault(f => f.Word == w && f.Bit == b);
                if (hit.Name is null) rest.Add((w, b));
                else if (!names.Contains(hit.Name)) names.Add(hit.Name);
            }
        return (names, rest);
    }

    public static (List<string> Names, List<int> Unnamed) RootFlagNames(uint value)
    {
        var names = new List<string>();
        var rest = new List<int>();
        for (int b = 0; b < 32; b++)
        {
            if ((value >> b & 1) == 0) continue;
            var hit = RootFlags.FirstOrDefault(f => f.Bit == b);
            if (hit.Name is null) rest.Add(b);
            else if (!names.Contains(hit.Name)) names.Add(hit.Name);
        }
        return (names, rest);
    }

    public static List<string> LayerNames(ulong mask)
    {
        if (mask == ulong.MaxValue) return ["all"];
        var list = new List<string>();
        for (int b = 0; b < 64; b++)
            if ((mask >> b & 1) != 0)
                list.Add(Layers.FirstOrDefault(l => l.Bit == b).Name ?? $"layer_{b}");
        return list;
    }
}
