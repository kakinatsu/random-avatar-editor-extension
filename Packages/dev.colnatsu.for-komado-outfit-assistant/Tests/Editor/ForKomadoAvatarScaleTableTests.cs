using NUnit.Framework;

namespace ForKomadoTools.AvatarScale.Tests
{
    public class ForKomadoAvatarScaleTableTests
    {
        // 倍率がないと、GetMultiplierがエラーを出し、Test Runnerが失敗にする
        [Test]
        public void EveryPairHasMultiplier([Values] ForKomadoAvatar source, [Values] ForKomadoAvatar target)
        {
            Assert.That(ForKomadoAvatarScaleTable.GetMultiplier(source, target), Is.GreaterThan(0f));
        }
    }
}
