Feature: ReferenceAccessToken
	Check the access to the protected API with a reference access token

Scenario: API can be accessed when the reference access token has the required scope
	When execute HTTP POST request 'http://localhost/token'
	| Key           | Value              |
	| client_id     | seventySixClient   |
	| client_secret | password           |
	| scope         | users              |
	| grant_type    | client_credentials |

	And extract JSON from body
	And extract parameter '$.access_token' from JSON body into 'accessToken'

	And execute HTTP POST JSON request 'http://localhost/users'
	| Key           | Value                |
	| Authorization | Bearer $accessToken$ |
	| name          | refTokenUser         |

	Then HTTP status code equals to '201'
