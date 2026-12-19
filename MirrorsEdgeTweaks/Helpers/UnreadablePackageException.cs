using System.IO;

namespace MirrorsEdgeTweaks.Helpers
{
    // A damaged package carries the check it failed as an InvalidDataException, which error dialogs show as the details.
    public sealed class UnreadablePackageException : UserFacingException
    {
        private UnreadablePackageException(string message) : base(message) { }

        private UnreadablePackageException(string message, string check) : base(message, new InvalidDataException(check)) { }

        public static UnreadablePackageException NotMirrorsEdge(string fileName) => new(
            $"{fileName} is not a Mirror's Edge package, so Mirror's Edge Tweaks cannot read it. Verify your game files to restore it.");

        public static UnreadablePackageException StillCompressed(string fileName) => new(
            $"{fileName} is still compressed, so Mirror's Edge Tweaks cannot read it. " +
            "Select your game directory again so that Tweaks can decompress it, or verify your game files.");

        public static UnreadablePackageException Damaged(string fileName, string check) => new(
            $"{fileName} is damaged, so Mirror's Edge Tweaks cannot read it. Verify your game files to restore it.", check);
    }
}
