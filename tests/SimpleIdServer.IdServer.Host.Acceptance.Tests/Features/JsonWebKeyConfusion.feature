Feature: JsonWebKeyConfusion
	Check a signature is always verified with the public key (n & e) of the JSON Web Key and never with its certificate (x5c)

Scenario: A forged DPoP proof cannot be used to impersonate a client using the private_key_jwt authentication method
	When build RSA DPoP proof with public key of the client 'sevenClient', certificate of the attacker and algorithm 'RS384'
	| Key | Value                        |
	| htm | POST                         |
	| htu | https://localhost:8080/token |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key           | Value              |
	| grant_type    | client_credentials |
	| scope         | firstScope         |
	| client_id     | sixtyThreeClient   |
	| client_secret | password           |
	| DPoP          | $DPOP$             |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_dpop_proof'
	And JSON '$.error_description'='the DPoP signature is not valid'

	When attacker builds client assertion for the client 'sevenClient' with algorithm 'RS384'

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                   | Value                                                  |
	| grant_type            | client_credentials                                     |
	| scope                 | secondScope                                            |
	| client_id             | sevenClient                                            |
	| client_assertion_type | urn:ietf:params:oauth:client-assertion-type:jwt-bearer |
	| client_assertion      | $clientAssertion$                                      |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_client'

	When client 'sevenClient' builds client assertion with algorithm 'RS384'

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                   | Value                                                  |
	| grant_type            | client_credentials                                     |
	| scope                 | secondScope                                            |
	| client_id             | sevenClient                                            |
	| client_assertion_type | urn:ietf:params:oauth:client-assertion-type:jwt-bearer |
	| client_assertion      | $clientAssertion$                                      |

	And extract JSON from body
	Then HTTP status code equals to '200'
	And JSON '$.scope'='secondScope'

Scenario: A stolen refresh token bound to a DPoP key cannot be used without the private key
	When build RSA DPoP proof with key of the victim and algorithm 'RS256'
	| Key | Value                        |
	| htm | POST                         |
	| htu | https://localhost:8080/token |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key           | Value              |
	| grant_type    | client_credentials |
	| scope         | firstScope         |
	| client_id     | sixtyThreeClient   |
	| client_secret | password           |
	| DPoP          | $DPOP$             |

	And extract JSON from body
	And extract parameter '$.refresh_token' from JSON body into 'refreshToken'

	And build RSA DPoP proof with public key of the victim, certificate of the attacker and algorithm 'RS512'
	| Key | Value                        |
	| htm | POST                         |
	| htu | https://localhost:8080/token |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key           | Value            |
	| grant_type    | refresh_token    |
	| refresh_token | $refreshToken$   |
	| client_id     | sixtyThreeClient |
	| client_secret | password         |
	| DPoP          | $DPOP$           |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_dpop_proof'
	And JSON '$.error_description'='the DPoP signature is not valid'

	When build RSA DPoP proof with key of the victim and algorithm 'RS512'
	| Key | Value                        |
	| htm | POST                         |
	| htu | https://localhost:8080/token |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key           | Value            |
	| grant_type    | refresh_token    |
	| refresh_token | $refreshToken$   |
	| client_id     | sixtyThreeClient |
	| client_secret | password         |
	| DPoP          | $DPOP$           |

	And extract JSON from body
	Then HTTP status code equals to '200'
	And JSON '$.token_type'='DPoP'
