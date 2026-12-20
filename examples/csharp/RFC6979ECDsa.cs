using System.Security.Cryptography;

using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Utilities;

/// <summary>
/// An ECDSA key of P-256 signing deterministically, as RFC 6979 says, for DCC.NET, which signs with an ECDsa of .NET:
/// the same document signed by the same key gives the same signature, run after run, as POI signs its own documents.
/// </summary>
public sealed class RFC6979ECDsa : ECDsa
{

    private readonly ECPrivateKeyParameters  privateKey;
    private readonly ECPublicKeyParameters   publicKey;

    // The given private key of P-256, as its organization keeps it.
    public RFC6979ECDsa(ECPrivateKeyParameters PrivateKey)
    {

        if (PrivateKey.Parameters.Curve.FieldSize != 256)
            throw new ArgumentException("RFC6979ECDsa signs with a key of P-256 only!", nameof(PrivateKey));

        privateKey          = PrivateKey;
        publicKey           = new ECPublicKeyParameters(PrivateKey.Parameters.G.Multiply(PrivateKey.D).Normalize(), PrivateKey.Parameters);
        KeySizeValue        = 256;
        LegalKeySizesValue  = [ new KeySizes(256, 256, 0) ];

    }

    // The signature of the given hash, r || s (IEEE P1363), its k derived from the key and the hash by HMAC-SHA-256.
    public override Byte[] SignHash(Byte[] Hash)
    {

        var signer = new ECDsaSigner(new HMacDsaKCalculator(new Sha256Digest()));
        signer.Init(true, privateKey);

        var rs = signer.GenerateSignature(Hash);

        return [ .. BigIntegers.AsUnsignedByteArray(32, rs[0]), .. BigIntegers.AsUnsignedByteArray(32, rs[1]) ];

    }

    public override Boolean VerifyHash(Byte[] Hash, Byte[] Signature)
    {

        if (Signature.Length != 64)
            return false;

        var verifier = new ECDsaSigner();
        verifier.Init(false, publicKey);

        return verifier.VerifySignature(Hash,
                                        new Org.BouncyCastle.Math.BigInteger(1, Signature, 0,  32),
                                        new Org.BouncyCastle.Math.BigInteger(1, Signature, 32, 32));

    }

    protected override Byte[] HashData(Byte[] Data, Int32 Offset, Int32 Count, HashAlgorithmName HashAlgorithm)
        => CryptographicOperations.HashData(HashAlgorithm, Data.AsSpan(Offset, Count));

    protected override Byte[] HashData(Stream Data, HashAlgorithmName HashAlgorithm)
        => CryptographicOperations.HashData(HashAlgorithm, Data);

    // Its public key, for the SubjectPublicKeyInfo DCC.NET embeds; its private key is not given out.
    public override ECParameters ExportParameters(Boolean IncludePrivateParameters)
    {

        if (IncludePrivateParameters)
            throw new CryptographicException("RFC6979ECDsa does not give out its private key!");

        return new ECParameters {
                   Curve  = ECCurve.NamedCurves.nistP256,
                   Q      = new ECPoint {
                                X = BigIntegers.AsUnsignedByteArray(32, publicKey.Q.AffineXCoord.ToBigInteger()),
                                Y = BigIntegers.AsUnsignedByteArray(32, publicKey.Q.AffineYCoord.ToBigInteger())
                            }
               };

    }

    public override void ImportParameters(ECParameters Parameters)
        => throw new NotSupportedException();

    public override void GenerateKey(ECCurve Curve)
        => throw new NotSupportedException();

}
