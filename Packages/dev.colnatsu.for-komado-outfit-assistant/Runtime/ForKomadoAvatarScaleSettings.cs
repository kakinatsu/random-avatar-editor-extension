using nadena.dev.ndmf;
using UnityEngine;

namespace ForKomadoTools.AvatarScale
{
    public enum ForKomadoAvatar
    {
        Chocolat,
        Chiffon,
        Plum,
        Lime
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("アバター改変ツール詰め合わせ/for こまど お着替えアシスト設定")]
    [HelpURL("https://modular-avatar.nadena.dev/docs/extending")]
    public sealed class ForKomadoAvatarScaleSettings : MonoBehaviour, INDMFEditorOnly
    {
        [SerializeField] private ForKomadoAvatar sourceAvatar = ForKomadoAvatar.Chocolat;
        [SerializeField] private ForKomadoAvatar targetAvatar = ForKomadoAvatar.Chiffon;

        public ForKomadoAvatar SourceAvatar
        {
            get => sourceAvatar;
            set => sourceAvatar = value;
        }

        public ForKomadoAvatar TargetAvatar
        {
            get => targetAvatar;
            set => targetAvatar = value;
        }

        public float Multiplier => ForKomadoAvatarScaleTable.GetMultiplier(sourceAvatar, targetAvatar);
    }

    public static class ForKomadoAvatarScaleTable
    {
        // こまどさんの公式の倍率。計算で求めず、公式の数字をそのまま書く
        // 行（変換元）も列（変換先）も、ForKomadoAvatarと同じ順に並べる
        private static readonly float[,] OfficialMultipliers =
        {
            //              Chocolat Chiffon  Plum     Lime
            /* Chocolat */ { 1f,      1f,      1.051f,  1.115f },
            /* Chiffon  */ { 1f,      1f,      1.051f,  1.115f },
            /* Plum     */ { 0.9512f, 0.9512f, 1f,      1.061f },
            /* Lime     */ { 0.8965f, 0.8965f, 0.9425f, 1f }
        };

        public static float GetMultiplier(ForKomadoAvatar source, ForKomadoAvatar target)
        {
            if ((int)source >= OfficialMultipliers.GetLength(0) || (int)target >= OfficialMultipliers.GetLength(1))
            {
                Debug.LogError($"未定義のスケール変換です: {source} -> {target}");
                return 1f;
            }

            return OfficialMultipliers[(int)source, (int)target];
        }

        public static bool TryDetect(GameObject gameObject, out ForKomadoAvatar avatar)
        {
            Transform current = gameObject != null ? gameObject.transform : null;
            while (current != null)
            {
                if (TryDetectText(current.name, out avatar))
                {
                    return true;
                }

                current = current.parent;
            }

            avatar = default;
            return false;
        }

        public static bool TryDetectText(string text, out ForKomadoAvatar avatar)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                avatar = default;
                return false;
            }

            string normalized = text.ToLowerInvariant();
            bool chocolat = normalized.Contains("chocolat") || text.Contains("ショコラ");
            bool chiffon = normalized.Contains("chiffon") || text.Contains("シフォン");
            bool plum = normalized.Contains("plum") || text.Contains("プラム");
            bool lime = normalized.Contains("lime") || text.Contains("ライム");

            int matchCount = (chocolat ? 1 : 0) +
                             (chiffon ? 1 : 0) +
                             (plum ? 1 : 0) +
                             (lime ? 1 : 0);
            if (matchCount != 1)
            {
                avatar = default;
                return false;
            }

            if (chocolat)
            {
                avatar = ForKomadoAvatar.Chocolat;
                return true;
            }

            if (chiffon)
            {
                avatar = ForKomadoAvatar.Chiffon;
                return true;
            }

            if (plum)
            {
                avatar = ForKomadoAvatar.Plum;
                return true;
            }

            if (lime)
            {
                avatar = ForKomadoAvatar.Lime;
                return true;
            }

            avatar = default;
            return false;
        }
    }
}
