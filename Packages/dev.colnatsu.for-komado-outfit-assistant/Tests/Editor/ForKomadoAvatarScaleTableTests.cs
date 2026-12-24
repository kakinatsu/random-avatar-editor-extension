using NUnit.Framework;

namespace ForKomadoTools.AvatarScale.Tests
{
    public class ForKomadoAvatarScaleTableTests
    {
        // 倍率を書き漏らすと、GetMultiplierがエラーを出し、Test Runnerが失敗にする
        [Test]
        public void EveryAvatarHasScale([Values] ForKomadoAvatar avatar)
        {
            Assert.That(ForKomadoAvatarScaleTable.GetMultiplier(avatar, avatar), Is.EqualTo(1f));
        }

        // 0.21.0まで、組み合わせごとに登録していた倍率（有効数字4桁）
        [TestCase(ForKomadoAvatar.Chocolat, ForKomadoAvatar.Chiffon, 1f)]
        [TestCase(ForKomadoAvatar.Chocolat, ForKomadoAvatar.Plum, 1.051f)]
        [TestCase(ForKomadoAvatar.Chiffon, ForKomadoAvatar.Plum, 1.051f)]
        [TestCase(ForKomadoAvatar.Plum, ForKomadoAvatar.Chocolat, 0.9512f)]
        [TestCase(ForKomadoAvatar.Plum, ForKomadoAvatar.Chiffon, 0.9512f)]
        [TestCase(ForKomadoAvatar.Plum, ForKomadoAvatar.Lime, 1.061f)]
        [TestCase(ForKomadoAvatar.Lime, ForKomadoAvatar.Plum, 0.9425f)]
        [TestCase(ForKomadoAvatar.Chocolat, ForKomadoAvatar.Lime, 1.115f)]
        [TestCase(ForKomadoAvatar.Chiffon, ForKomadoAvatar.Lime, 1.115f)]
        [TestCase(ForKomadoAvatar.Lime, ForKomadoAvatar.Chocolat, 0.8965f)]
        [TestCase(ForKomadoAvatar.Lime, ForKomadoAvatar.Chiffon, 0.8965f)]
        public void MultiplierMatchesPreviousTable(ForKomadoAvatar source, ForKomadoAvatar target, float expected)
        {
            Assert.That(ForKomadoAvatarScaleTable.GetMultiplier(source, target), Is.EqualTo(expected).Within(0.05).Percent);
        }
    }
}
