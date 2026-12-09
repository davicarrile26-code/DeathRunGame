using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

public static class LocalIdentityStore
{
    private const string NicknameKey = "DeathRun.Local.Nickname";
    private const string SaltKey = "DeathRun.Local.PasswordSalt";
    private const string HashKey = "DeathRun.Local.PasswordHash";
    private const int Iterations = 80000;

    public static bool HasAccount
    {
        get
        {
            return PlayerPrefs.HasKey(NicknameKey) &&
                   PlayerPrefs.HasKey(SaltKey) &&
                   PlayerPrefs.HasKey(HashKey);
        }
    }

    public static string SavedNickname
    {
        get { return PlayerPrefs.GetString(NicknameKey, string.Empty); }
    }

    public static bool Register(string nickname, string password, out string error)
    {
        error = string.Empty;
        nickname = (nickname ?? string.Empty).Trim();
        password = password ?? string.Empty;

        if (nickname.Length < 3 || nickname.Length > 16)
        {
            error = "O nickname precisa ter de 3 a 16 caracteres.";
            return false;
        }

        if (password.Length < 4)
        {
            error = "A senha precisa ter pelo menos 4 caracteres.";
            return false;
        }

        if (HasAccount)
        {
            error = "Ja existe um cadastro neste aparelho.";
            return false;
        }

        try
        {
            byte[] salt = new byte[16];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(salt);
            }

            byte[] hash = DerivePassword(password, salt);
            PlayerPrefs.SetString(NicknameKey, nickname);
            PlayerPrefs.SetString(SaltKey, Convert.ToBase64String(salt));
            PlayerPrefs.SetString(HashKey, Convert.ToBase64String(hash));
            PlayerPrefs.Save();
            return true;
        }
        catch (Exception)
        {
            error = "Nao foi possivel salvar o cadastro neste aparelho.";
            return false;
        }
    }

    public static bool Login(string nickname, string password, out string error)
    {
        error = string.Empty;
        nickname = (nickname ?? string.Empty).Trim();
        password = password ?? string.Empty;

        if (!HasAccount)
        {
            error = "Nenhum cadastro local foi encontrado.";
            return false;
        }

        if (!string.Equals(nickname, SavedNickname, StringComparison.OrdinalIgnoreCase))
        {
            error = "Nickname ou senha incorretos.";
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(PlayerPrefs.GetString(SaltKey));
            byte[] expected = Convert.FromBase64String(PlayerPrefs.GetString(HashKey));
            byte[] actual = DerivePassword(password, salt);

            if (!ConstantTimeEquals(expected, actual))
            {
                error = "Nickname ou senha incorretos.";
                return false;
            }

            return true;
        }
        catch (Exception)
        {
            error = "O cadastro local esta invalido. Apague os dados do jogo e cadastre novamente.";
            return false;
        }
    }

    public static void DeleteLocalAccount()
    {
        PlayerPrefs.DeleteKey(NicknameKey);
        PlayerPrefs.DeleteKey(SaltKey);
        PlayerPrefs.DeleteKey(HashKey);
        PlayerPrefs.Save();
    }

    private static byte[] DerivePassword(string password, byte[] salt)
    {
        using (Rfc2898DeriveBytes derive = new Rfc2898DeriveBytes(
            password, salt, Iterations, HashAlgorithmName.SHA256))
        {
            return derive.GetBytes(32);
        }
    }

    private static bool ConstantTimeEquals(byte[] left, byte[] right)
    {
        if (left == null || right == null || left.Length != right.Length)
            return false;

        int difference = 0;
        for (int i = 0; i < left.Length; i++)
            difference |= left[i] ^ right[i];

        return difference == 0;
    }
}
