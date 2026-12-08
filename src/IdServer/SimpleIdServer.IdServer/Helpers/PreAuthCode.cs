// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

using System;
using System.Collections.Generic;

namespace SimpleIdServer.IdServer.Helpers
{
    public class PreAuthCode
    {
        public string ClientId { get; set; }
        public string Code {  get; set; }
        public IEnumerable<string> Scopes { get; set; }
        public string TransactionCode { get; set; }
        public string UserId { get; set; }
        /// <summary>
        /// Number of invalid transaction codes received for this pre-authorized code.
        /// </summary>
        public int NbInvalidTransactionCodes { get; set; }
        public DateTime ExpirationDateTime { get; set; }
    }
}
