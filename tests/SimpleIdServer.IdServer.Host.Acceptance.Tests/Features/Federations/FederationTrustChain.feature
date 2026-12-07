Feature: FederationTrustChain
	Check only the members of the federation can be registered, and they cannot choose their privileges

Scenario: An entity cannot be registered automatically by claiming to be the trust anchor
	Given attacker publishes the entity configuration of 'http://ta.com' on 'http://attacker.com'
	| Key       | Value               |
	| client_id | http://attacker.com |
	| scope     | openid users        |

	When execute HTTP POST request 'https://localhost:8080/par'
	| Key           | Value                             |
	| client_id     | http://attacker.com               |
	| response_type | code                              |
	| scope         | openid                            |
	| state         | state                             |
	| redirect_uri  | https://relyingparty.com/callback |

	And attacker builds client assertion for 'http://attacker.com'

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                   | Value                                                  |
	| grant_type            | client_credentials                                     |
	| scope                 | users                                                  |
	| client_id             | http://attacker.com                                    |
	| client_assertion_type | urn:ietf:params:oauth:client-assertion-type:jwt-bearer |
	| client_assertion      | $clientAssertion$                                      |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_client'

Scenario: The entity configuration must belong to the client
	Given attacker publishes the entity configuration of 'http://ta.com' on 'http://attacker2.com'
	| Key       | Value                |
	| client_id | http://attacker2.com |

	When execute HTTP POST request 'https://localhost:8080/par'
	| Key           | Value                             |
	| client_id     | http://attacker2.com              |
	| response_type | code                              |
	| scope         | openid                            |
	| state         | state                             |
	| redirect_uri  | https://relyingparty.com/callback |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_request'
	And JSON '$.error_description'='the entity configuration doesn't belong to the entity http://attacker2.com'

Scenario: An entity cannot be registered explicitly by claiming to be the trust anchor
	Given attacker builds the entity statement of 'http://ta.com'
	| Key       | Value               |
	| client_id | http://attacker.com |

	When execute HTTP POST request 'https://localhost:8080/federation_registration', content-type 'application/entity-statement+jwt', content '$entityStatement$'

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='missing_trust_anchor'
	And JSON '$.error_description'='no trust anchor can be resolved'

Scenario: An authority cannot claim to be the trust anchor
	Given attacker publishes the federation authority 'http://ta.com' on 'http://authority.com', which trusts 'http://attacker.com'
	And attacker builds the entity statement of 'http://attacker.com', with authority 'http://authority.com'
	| Key       | Value               |
	| client_id | http://attacker.com |

	When execute HTTP POST request 'https://localhost:8080/federation_registration', content-type 'application/entity-statement+jwt', content '$entityStatement$'

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_request'
	And JSON '$.error_description'='the entity configuration doesn't belong to the entity http://authority.com'

Scenario: An entity cannot be registered with an unknown authority
	Given attacker publishes the federation authority 'http://authority.com' on 'http://authority.com', which trusts 'http://attacker.com'
	And attacker builds the entity statement of 'http://attacker.com', with authority 'http://authority.com'
	| Key       | Value               |
	| client_id | http://attacker.com |

	When execute HTTP POST request 'https://localhost:8080/federation_registration', content-type 'application/entity-statement+jwt', content '$entityStatement$'

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='missing_trust_anchor'
	And JSON '$.error_description'='no trust anchor can be resolved'

Scenario: The entity statement of a Relying Party cannot be forged
	Given attacker builds the entity statement of 'http://rp.com', with authority 'http://ta.com'
	| Key       | Value         |
	| client_id | http://rp.com |

	When execute HTTP POST request 'https://localhost:8080/federation_registration', content-type 'application/entity-statement+jwt', content '$entityStatement$'

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_trust_chain'
	And JSON '$.error_description'='the trust chain is not valid'

Scenario: A Relying Party cannot get the secrets of another client
	Given trusted Relying Party 'http://rp2.com' builds its entity statement
	| Key       | Value       |
	| client_id | thirdClient |

	When execute HTTP POST request 'https://localhost:8080/federation_registration', content-type 'application/entity-statement+jwt', content '$entityStatement$'

	And extract the Relying Party from the registration response
	Then HTTP status code equals to '200'
	And JSON '$.client_id'='http://rp2.com'
	And JSON doesn't exist '$.client_secrets'

Scenario: A Relying Party cannot get a client created by an administrator
	Given trusted Relying Party 'http://rp4.com' builds its entity statement
	| Key       | Value          |
	| client_id | http://rp4.com |

	When execute HTTP POST request 'https://localhost:8080/federation_registration', content-type 'application/entity-statement+jwt', content '$entityStatement$'

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_request'
	And JSON '$.error_description'='the client http://rp4.com already exists and is not managed by the federation'

Scenario: A Relying Party cannot choose its privileges
	Given trusted Relying Party 'http://rp3.com' builds its entity statement
	| Key                       | Value                               |
	| scope                     | openid profile offline_access users |
	| is_public                 | true                                |
	| is_token_exchange_enabled | true                                |
	| is_self_issue_enabled     | true                                |
	| registration_access_token | token                               |

	When execute HTTP POST request 'https://localhost:8080/federation_registration', content-type 'application/entity-statement+jwt', content '$entityStatement$'

	And extract the Relying Party from the registration response
	Then HTTP status code equals to '200'
	And JSON '$.client_id'='http://rp3.com'
	And Relying Party scopes are 'offline_access openid profile'
	And JSON '$.is_public'='false'
	And JSON '$.is_token_exchange_enabled'='false'
	And JSON '$.is_self_issue_enabled'='false'
	And JSON doesn't exist '$.registration_access_token'
