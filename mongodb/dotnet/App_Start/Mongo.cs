using System;
using System.Configuration;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using MongoDB.Driver;

public static class Mongo
{
    // One client for the whole application: it holds the connection pool.
    private static readonly Lazy<MongoClient> Shared =
        new Lazy<MongoClient>(Connect);

    public static MongoClient Client => Shared.Value;

    private static MongoClient Connect()
    {
        var app = ConfigurationManager.AppSettings;
        var password = Environment.GetEnvironmentVariable("DB_PASSWORD")
            ?? throw new InvalidOperationException("DB_PASSWORD is not set");
        var settings = MongoClientSettings.FromConnectionString(
            "mongodb://" + app["Mongo.Host"] +
            "/?directConnection=true" +
            "&tls=true&w=majority&connectTimeoutMS=5000" +
            "&serverSelectionTimeoutMS=15000");
        settings.Credential = MongoCredential.CreateCredential(
            "admin", app["Mongo.User"], password);
        settings.SslSettings = new SslSettings
        {
            ServerCertificateValidationCallback =
                Validator(app["Mongo.CaFile"], checkName: false),
        };
        return new MongoClient(settings);
    }

    // .NET Framework has no CustomTrustStore: build the chain with the CA
    // as an extra certificate, then require the CA as its root.
    private static RemoteCertificateValidationCallback Validator(
        string caPath, bool checkName)
    {
        var ca = new X509Certificate2(caPath);
        return (sender, cert, peerChain, errors) =>
        {
            if (cert == null)
            {
                return false;
            }
            if (checkName &&
                (errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
            {
                return false;
            }
            using (var chain = new X509Chain())
            {
                chain.ChainPolicy.ExtraStore.Add(ca);
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                chain.ChainPolicy.VerificationFlags =
                    X509VerificationFlags.AllowUnknownCertificateAuthority;
                if (!chain.Build(new X509Certificate2(cert)))
                {
                    return false;
                }
                var root = chain.ChainElements[chain.ChainElements.Count - 1];
                return root.Certificate.Thumbprint == ca.Thumbprint;
            }
        };
    }
}
