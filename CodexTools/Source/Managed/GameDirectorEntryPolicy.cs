using System;

namespace BannerlordAnimationRender
{
    internal static class GameDirectorEntryPolicy
    {
        internal static bool CanStartStandalone(bool client, bool multiplayer, bool hasGame, bool hasMission, bool loading)
        {
            return client && !multiplayer && !hasGame && !hasMission && !loading;
        }

        internal static bool IsSceneIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 256 || value != value.Trim()) return false;
            foreach (char character in value)
                if (char.IsControl(character) || character == '\\' || character == '/' || character == ':' ||
                    character == '*' || character == '?' || character == '"' || character == '<' || character == '>' ||
                    character == '|') return false;
            return value != "." && value != "..";
        }
    }
}
