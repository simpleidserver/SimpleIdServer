Feature: ReferenceAccessTokenErrors
	Check errors returned by the protected API when the bearer token is not a valid reference access token

Scenario: users API cannot be accessed when the reference access token doesn't have the required scope
	When execute HTTP POST request 'http://localhost/token'
	| Key           | Value              |
	| client_id     | seventySixClient   |
	| client_secret | password           |
	| scope         | firstScope         |
	| grant_type    | client_credentials |

	And extract JSON from body
	And extract parameter '$.access_token' from JSON body into 'accessToken'

	And execute HTTP POST JSON request 'http://localhost/users'
	| Key           | Value                |
	| Authorization | Bearer $accessToken$ |
	| name          | refTokenUser1        |

	And extract JSON from body

	Then HTTP status code equals to '401'
	Then JSON 'error'='request_denied'

Scenario: clients API cannot be accessed when the reference access token doesn't have the required scope
	When execute HTTP POST request 'http://localhost/token'
	| Key           | Value              |
	| client_id     | seventySixClient   |
	| client_secret | password           |
	| scope         | firstScope         |
	| grant_type    | client_credentials |

	And extract JSON from body
	And extract parameter '$.access_token' from JSON body into 'accessToken'

	And execute HTTP GET request 'http://localhost/clients/firstClient'
	| Key           | Value                |
	| Authorization | Bearer $accessToken$ |

	And extract JSON from body

	Then HTTP status code equals to '401'
	Then JSON 'error'='request_denied'

Scenario: UMA resources API cannot be accessed when the reference access token doesn't have the required scope
	When execute HTTP POST request 'http://localhost/token'
	| Key           | Value              |
	| client_id     | seventySixClient   |
	| client_secret | password           |
	| scope         | firstScope         |
	| grant_type    | client_credentials |

	And extract JSON from body
	And extract parameter '$.access_token' from JSON body into 'accessToken'

	And execute HTTP GET request 'http://localhost/rreguri'
	| Key           | Value                |
	| Authorization | Bearer $accessToken$ |

	And extract JSON from body

	Then HTTP status code equals to '400'
	Then JSON 'error'='request_denied'

Scenario: expired reference access token is rejected
	When execute HTTP POST request 'http://localhost/token'
	| Key           | Value              |
	| client_id     | seventySevenClient |
	| client_secret | password           |
	| scope         | users              |
	| grant_type    | client_credentials |

	And extract JSON from body
	And extract parameter '$.access_token' from JSON body into 'accessToken'

	And execute HTTP POST JSON request 'http://localhost/users'
	| Key           | Value                |
	| Authorization | Bearer $accessToken$ |
	| name          | refTokenUser2        |

	And extract JSON from body

	Then HTTP status code equals to '401'
	Then JSON 'error'='invalid_request'

Scenario: reference access token coming from a different issuer is rejected
	When execute HTTP POST request 'http://localhost/token'
	| Key           | Value              |
	| client_id     | seventySixClient   |
	| client_secret | password           |
	| scope         | users              |
	| grant_type    | client_credentials |

	And extract JSON from body
	And extract parameter '$.access_token' from JSON body into 'accessToken'

	And execute HTTP POST JSON request 'http://otherissuer/users'
	| Key           | Value                |
	| Authorization | Bearer $accessToken$ |
	| name          | refTokenUser3        |

	And extract JSON from body

	Then HTTP status code equals to '401'
	Then JSON 'error'='invalid_request'

Scenario: refresh token cannot be used as an access token
	Given authenticate a user
	When execute HTTP GET request 'http://localhost/authorization'
	| Key           | Value                            |
	| response_type | code                             |
	| client_id     | thirtySixClient                  |
	| state         | state                            |
	| response_mode | query                            |
	| scope         | openid email role offline_access |
	| redirect_uri  | http://localhost:8080            |
	| nonce         | nonce                            |
	| display       | popup                            |

	And extract parameter 'code' from redirect url

	And execute HTTP POST request 'http://localhost/token'
	| Key           | Value                 |
	| grant_type    | authorization_code    |
	| code          | $code$                |
	| client_id     | thirtySixClient       |
	| client_secret | password              |
	| redirect_uri  | http://localhost:8080 |

	And extract JSON from body
	And extract parameter 'refresh_token' from JSON body

	And execute HTTP POST JSON request 'http://localhost/users'
	| Key           | Value                  |
	| Authorization | Bearer $refresh_token$ |
	| name          | refTokenUser4          |

	And extract JSON from body

	Then HTTP status code equals to '401'
	Then JSON 'error'='invalid_token'
