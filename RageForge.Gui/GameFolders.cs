/* RAGEFORGE - Game Folders */

using System;
using System.IO;
using System.Linq;
using RageForge.Gta5;

namespace RageForge.Gui;

public enum GameKind
{
    Gta5,
    Rdr2,
    Gta6,
}

public static class GameFolders
{
    private static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge");

    private static string FileFor(GameKind game) => Path.Combine(SettingsDir, game switch
    {
        GameKind.Gta5 => "gtav_folder.txt",
        GameKind.Rdr2 => "rdr2_folder.txt",
        _ => "lastfolder.txt",
    });

    public static string? Get(GameKind game)
    {
        try
        {
            var path = File.Exists(FileFor(game)) ? File.ReadAllText(FileFor(game)).Trim() : null;
            return string.IsNullOrEmpty(path) ? null : path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Set(GameKind game, string folder)
    {
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllText(FileFor(game), folder);
    }

    public static string? Validate(GameKind game, string folder)
    {
        if (!Directory.Exists(folder))
            return "This folder does not exist.";
        return game switch
        {
            GameKind.Gta5 => Gta5Game.LooksLikeGameFolder(folder)
                ? null
                : "No GTA5.exe and common.rpf in this folder. Pick the GTA V install folder.",
            GameKind.Rdr2 => RageForge.Rdr2.Rdr2Game.LooksLikeGameFolder(folder)
                ? null
                : "No RDR2.exe and .rpf archives in this folder. Pick the Red Dead Redemption 2 install folder.",
            _ => HasArchives(folder)
                ? null
                : "No .rpf archives in this folder. Pick the folder that contains the game's archives.",
        };
    }

    private static bool HasArchives(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*.rpf", SearchOption.AllDirectories).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
