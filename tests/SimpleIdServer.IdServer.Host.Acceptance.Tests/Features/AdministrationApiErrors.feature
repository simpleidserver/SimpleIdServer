Feature: AdministrationApiErrors
	Check the administration API cannot be accessed without a valid access token

Scenario Outline: access token is required to access to the administration API
	When execute HTTP GET request 'http://localhost/<path>'
	| Key | Value |

	And extract JSON from body

	Then HTTP status code equals to '401'
	Then JSON 'error'='access_denied'
	Then JSON 'error_description'='missing token'

	Examples:
	| path                            |
	| recurringjobs                   |
	| recurringjobs/failedjobs        |
	| stats                           |
	| templates                       |
	| templates/active                |
	| registrationworkflows           |
	| registrationworkflows/unknown   |
	| authmethods                     |
	| errormessages/unknown/relaunch  |

Scenario: access token is required to relaunch all the error messages
	When execute HTTP POST JSON request 'http://localhost/errormessages/relaunch'
	| Key        | Value |
	| externalId | id    |

	And extract JSON from body

	Then HTTP status code equals to '401'
	Then JSON 'error'='access_denied'
	Then JSON 'error_description'='missing token'

Scenario Outline: scope is required to access to the administration API
	When execute HTTP POST request 'http://localhost/token'
	| Key           | Value              |
	| client_id     | seventyEightClient |
	| client_secret | password           |
	| scope         | firstScope         |
	| grant_type    | client_credentials |

	And extract JSON from body
	And extract parameter '$.access_token' from JSON body into 'accessToken'

	And execute HTTP GET request 'http://localhost/<path>'
	| Key           | Value                |
	| Authorization | Bearer $accessToken$ |

	And extract JSON from body

	Then HTTP status code equals to '401'
	Then JSON 'error'='request_denied'

	Examples:
	| path                            |
	| recurringjobs                   |
	| recurringjobs/failedjobs        |
	| stats                           |
	| templates                       |
	| templates/active                |
	| registrationworkflows           |
	| registrationworkflows/unknown   |
	| authmethods                     |
	| errormessages/unknown/relaunch  |
