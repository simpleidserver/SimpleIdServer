// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.IdentityModel.Tokens;
using System;
using System.Security.Cryptography;
using System.Text;

namespace SimpleIdServer.IdServer.Helpers;

/// <summary>
/// Generates the one-time secrets sent to users (reset password links, confirmation codes).
/// Each secret is drawn from a cryptographically secure random number generator and is never derived from a shared key.
/// </summary>
public static class SecureCodeGenerator
{
    /// <summary>
    /// Generate an unguessable token, encoded in base64url.
    /// </summary>
    public static string GenerateToken(int nbBytes = 32)
        => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(nbBytes));

    /// <summary>
    /// Generate a numeric code, for example to be typed by a user.
    /// </summary>
    public static string GenerateNumericCode(int nbDigits = 6)
    {
        if (nbDigits <= 0 || nbDigits > 9) throw new ArgumentOutOfRangeException(nameof(nbDigits));
        var max = (int)Math.Pow(10, nbDigits);
        return RandomNumberGenerator.GetInt32(0, max).ToString().PadLeft(nbDigits, '0');
    }

    /// <summary>
    /// Compute the hash of a secret, used as a cache key so the secret itself is never stored.
    /// </summary>
    public static string Hash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty)));

    /// <summary>
    /// Compare two secrets in constant time.
    /// </summary>
    public static bool AreEqual(string first, string second)
    {
        if (first == null || second == null) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(first), Encoding.UTF8.GetBytes(second));
    }
}
