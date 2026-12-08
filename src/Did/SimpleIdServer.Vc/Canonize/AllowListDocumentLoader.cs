// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using JsonLD.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SimpleIdServer.Vc.Canonize;

/// <summary>
/// Load only the JSON-LD contexts present in an allow list.
/// The @context of a document is chosen by its author : downloading any URL would allow server-side request forgery,
/// and a context modified after the signature would change the meaning of a signed document.
/// </summary>
public class AllowListDocumentLoader : DocumentLoader
{
    private static readonly ConcurrentDictionary<string, RemoteDocument> _cache = new ConcurrentDictionary<string, RemoteDocument>();

    /// <summary>
    /// JSON-LD contexts which can be loaded. Add the contexts of your own credentials to this list.
    /// </summary>
    public static ConcurrentDictionary<string, bool> AllowedContexts { get; } = new ConcurrentDictionary<string, bool>(new Dictionary<string, bool>
    {
        { "https://www.w3.org/2018/credentials/v1", true },
        { "https://www.w3.org/2018/credentials/examples/v1", true },
        { "https://www.w3.org/ns/credentials/v2", true },
        { "https://www.w3.org/ns/credentials/examples/v2", true },
        { "https://www.w3.org/ns/credentials/undefined-terms/v2", true },
        { "https://www.w3.org/ns/odrl.jsonld", true },
        { "https://www.w3.org/ns/did/v1", true },
        { "https://w3id.org/did/v1", true },
        { "https://w3id.org/security/v1", true },
        { "https://w3id.org/security/v2", true },
        { "https://w3id.org/security/data-integrity/v1", true },
        { "https://w3id.org/security/data-integrity/v2", true },
        { "https://w3id.org/security/suites/jws-2020/v1", true },
        { "https://w3id.org/security/suites/ed25519-2018/v1", true },
        { "https://w3id.org/security/suites/ed25519-2020/v1", true },
        { "https://w3id.org/security/suites/secp256k1-2019/v1", true },
        { "https://w3id.org/security/suites/secp256k1recovery-2020/v2", true },
        { "https://w3id.org/security/suites/x25519-2019/v1", true },
        { "https://w3id.org/security/suites/x25519-2020/v1", true },
        { "https://w3id.org/vc/status-list/2021/v1", true }
    }, StringComparer.Ordinal);

    public static void Allow(string url) => AllowedContexts.TryAdd(url, true);

    public override async Task<RemoteDocument> LoadDocumentAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !AllowedContexts.ContainsKey(url))
            throw new InvalidOperationException($"the JSON-LD context {url} is not allowed");
        if (_cache.TryGetValue(url, out var cached)) return cached;
        var result = await base.LoadDocumentAsync(url).ConfigureAwait(false);
        _cache.TryAdd(url, result);
        return result;
    }
}
