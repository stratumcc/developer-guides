using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

public static class ClusterCa
{
    // checkName: false for the HA address (certificates name only a node).
    public static RemoteCertificateValidationCallback Validator(
        string caPath, bool checkName)
    {
        // The file can hold two CAs (during a CA renewal, or a DR pair).
        var cas = new X509Certificate2Collection();
        cas.ImportFromPemFile(caPath);
        return (_, cert, _, errors) =>
        {
            if (cert is null)
            {
                return false;
            }
            if (checkName &&
                errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
            {
                return false;
            }
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(cas);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            return chain.Build(new X509Certificate2(cert));
        };
    }
}
