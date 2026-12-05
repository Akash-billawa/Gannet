using Gannet.Core.Updates;
using Xunit;

namespace Gannet.Core.Tests.Updates;

public class Ed25519VerifierTests
{
    private static readonly byte[] Key1 = Convert.FromHexString("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
    private static readonly byte[] Sig1 = Convert.FromHexString(
        "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e06522490155" +
        "5fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");

    [Fact]
    public void Rfc8032Vector1_EmptyMessage_Verifies()
        => Assert.True(Ed25519Verifier.Verify(Key1, Array.Empty<byte>(), Sig1));

    [Fact]
    public void Rfc8032Vector2_OneByteMessage_Verifies()
    {
        var key = Convert.FromHexString("3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c");
        var sig = Convert.FromHexString(
            "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da" +
            "085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00");
        Assert.True(Ed25519Verifier.Verify(key, new byte[] { 0x72 }, sig));
    }

    [Fact]
    public void Rfc8032Vector3_TwoByteMessage_Verifies()
    {
        var key = Convert.FromHexString("fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025");
        var sig = Convert.FromHexString(
            "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac" +
            "18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a");
        Assert.True(Ed25519Verifier.Verify(key, new byte[] { 0xaf, 0x82 }, sig));
    }

    [Fact]
    public void TamperedMessageSignatureOrKey_IsRejected()
    {
        Assert.False(Ed25519Verifier.Verify(Key1, new byte[] { 1 }, Sig1));
        var sigR = (byte[])Sig1.Clone(); sigR[0] ^= 1;
        Assert.False(Ed25519Verifier.Verify(Key1, Array.Empty<byte>(), sigR));
        var sigS = (byte[])Sig1.Clone(); sigS[40] ^= 1;
        Assert.False(Ed25519Verifier.Verify(Key1, Array.Empty<byte>(), sigS));
        var key = (byte[])Key1.Clone(); key[3] ^= 1;
        Assert.False(Ed25519Verifier.Verify(key, Array.Empty<byte>(), Sig1));
    }

    [Fact]
    public void NonCanonicalS_AndWrongLengths_AreRejected()
    {
        var malleable = (byte[])Sig1.Clone();
        for (var i = 31; i >= 0; i--)
        {
            malleable[32 + i] = 0xFF;
            if (i == 0) malleable[32] = 0xFF;
        }
        Assert.False(Ed25519Verifier.Verify(Key1, Array.Empty<byte>(), malleable));

        Assert.False(Ed25519Verifier.Verify(Key1[..31], Array.Empty<byte>(), Sig1));
        Assert.False(Ed25519Verifier.Verify(new byte[33], Array.Empty<byte>(), Sig1));
        Assert.False(Ed25519Verifier.Verify(Key1, Array.Empty<byte>(), Sig1[..63]));
        Assert.False(Ed25519Verifier.Verify(Key1, Array.Empty<byte>(), new byte[65]));
        Assert.False(Ed25519Verifier.Verify(new byte[32], Array.Empty<byte>(), new byte[64]));
        Assert.False(Ed25519Verifier.Verify(new byte[32], Array.Empty<byte>(), Sig1));
    }

    [Fact]
    public void TestSigner_MatchesRfcVectorAndRoundTrips()
    {
        var seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        Assert.Equal(Key1, Ed25519TestSigner.PublicKey(seed));
        var signature = Ed25519TestSigner.Sign(seed, Array.Empty<byte>());
        Assert.Equal(Sig1, signature);

        var message = System.Text.Encoding.UTF8.GetBytes("Gannet update manifest");
        var dynamicSignature = Ed25519TestSigner.Sign(seed, message);
        Assert.True(Ed25519Verifier.Verify(Key1, message, dynamicSignature));
    }
}
