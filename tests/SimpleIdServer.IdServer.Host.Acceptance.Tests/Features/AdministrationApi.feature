Feature: AdministrationApi
	Check the administration API can be accessed when the access token has the required scope

Scenario Outline: administration API can be accessed with the required scope
	When execute HTTP POST request 'http://localhost/token'
	| Key           | Value              |
	| client_id     | seventyEightClient |
	| client_secret | password           |
	| scope         | <scope>            |
	| grant_type    | client_credentials |

	And extract JSON from body
	And extract parameter '$.access_token' from JSON body into 'accessToken'

	And execute HTTP GET request 'http://localhost/<path>'
	| Key           | Value                |
	| Authorization | Bearer $accessToken$ |

	Then HTTP status code equals to '<status>'

	Examples:
	| path                            | scope                 | status |
	| recurringjobs                   | recurringjobs         | 200    |
	| recurringjobs/failedjobs        | recurringjobs         | 200    |
	| stats                           | auditing              | 200    |
	| templates                       | templates             | 200    |
	| registrationworkflows           | registrationworkflows | 200    |
	| registrationworkflows/unknown   | registrationworkflows | 404    |
	| authmethods                     | authenticationmethods | 200    |
	| errormessages/unknown/relaunch  | provisioning          | 404    |
