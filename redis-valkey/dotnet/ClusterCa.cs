using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using StackExchange.Redis;

public static class ClusterCa
{
    // Node certificates do not name the HA address: check the chain
    // against the cluster CA and accept only a host name mismatch.
    public static void Trust(ConfigurationOptions options, string caFile)
    {
        var roots = new X509Certificate2Collection();
        roots.ImportFromPemFile(caFile);
        options.CertificateValidation += (_, cert, _, errors) =>
        {
            const SslPolicyErrors allowed =
                SslPolicyErrors.RemoteCertificateNameMismatch
                | SslPolicyErrors.RemoteCertificateChainErrors;
            if (cert is null || (errors & ~allowed) != 0)
            {
                return false;
            }
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            return chain.Build(new X509Certificate2(cert));
        };
    }
}
