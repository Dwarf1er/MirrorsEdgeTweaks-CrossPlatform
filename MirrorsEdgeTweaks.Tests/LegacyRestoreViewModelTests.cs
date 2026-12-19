using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.ViewModels;

namespace MirrorsEdgeTweaks.Tests
{
    public class LegacyRestoreViewModelTests
    {
        private static readonly LegacyChangeReport NoChanges = new(Array.Empty<LegacyChange>());
        private static readonly LegacyChangeReport OlderChanges =
            new(new[] { new LegacyChange(LegacyFile.Engine, "Engine.u", "FOV patch from 4.3.0 or earlier") });

        [Fact]
        public void Intro_NamesOneDamagedPackage()
        {
            Assert.Equal("TdGame.u is damaged, so Mirror's Edge Tweaks cannot read it.",
                LegacyRestoreViewModel.Intro(NoChanges, new[] { LegacyFile.TdGame }));
        }

        [Fact]
        public void Intro_NamesBothDamagedPackages_AfterTheOlderChanges()
        {
            string intro = LegacyRestoreViewModel.Intro(OlderChanges, new[] { LegacyFile.Engine, LegacyFile.TdGame });

            Assert.StartsWith("Mirror's Edge Tweaks detected outdated patches", intro);
            Assert.EndsWith("\n\nEngine.u and TdGame.u are damaged, so Mirror's Edge Tweaks cannot read them.", intro);
        }

        [Fact]
        public void RestoredNotes_PointToTheVersionSelector_WhenADamagedTdGameUComesBackAsTheOriginal()
        {
            List<string> notes = LegacyRestoreViewModel.RestoredNotes(TweakScope.TdGame, "Original", engineDamaged: false, tdGameDamaged: true);

            Assert.Equal(2, notes.Count);
            Assert.Equal("The restored TdGame.u is the Original version. If you used the Time Trials Timer Fix or another TdGame version, " +
                "install it again from the TdGame version selector.", notes[0]);
            Assert.StartsWith("Mirror's Edge Tweaks could not tell from the damaged TdGame.u", notes[1]);
        }

        [Fact]
        public void RestoredNotes_LeaveOutTheVersionSelector_WhenTheHeaderIdentifiedAFix()
        {
            List<string> notes = LegacyRestoreViewModel.RestoredNotes(TweakScope.TdGame, "TdGame Fix (by Keku)", engineDamaged: false, tdGameDamaged: true);

            Assert.Equal(2, notes.Count);
            Assert.Equal("The restored TdGame.u is the TdGame Fix (by Keku) version.", notes[0]);
        }

        [Fact]
        public void RestoredNotes_OnlyNameTheVersion_ForOlderChanges()
        {
            Assert.Equal(new[] { "The restored TdGame.u is the Original version." },
                LegacyRestoreViewModel.RestoredNotes(TweakScope.TdGame, "Original", engineDamaged: false, tdGameDamaged: false));
        }

        [Fact]
        public void RestoredNotes_AskForTheFov_OnlyAfterADamagedEngineUIsRestored()
        {
            List<string> notes = LegacyRestoreViewModel.RestoredNotes(TweakScope.Engine, null, engineDamaged: true, tdGameDamaged: false);

            Assert.StartsWith("Mirror's Edge Tweaks could not tell from the damaged Engine.u", Assert.Single(notes));
            Assert.Empty(LegacyRestoreViewModel.RestoredNotes(TweakScope.None, null, engineDamaged: true, tdGameDamaged: false));
        }
    }
}
