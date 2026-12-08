Feature: PreAuthorizedCodeErrors
	Check errors returned when using 'urn:ietf:params:oauth:grant-type:pre-authorized_code' grant-type

Scenario: client must exists
	When execute HTTP POST request 'https://localhost:8080/token'
	| Key        | Value                                                |
	| grant_type | urn:ietf:params:oauth:grant-type:pre-authorized_code	|
	| client_id  | invalid                                              |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_client'
	And JSON '$.error_description'='unknown client invalid'

Scenario: client must supports the grant-type
	When execute HTTP POST request 'https://localhost:8080/token'
	| Key           | Value                                                |
	| grant_type    | urn:ietf:params:oauth:grant-type:pre-authorized_code |
	| client_id     | fiftySevenClient                                     |
	| client_secret | password                                             |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_client'
	And JSON '$.error_description'='grant type urn:ietf:params:oauth:grant-type:pre-authorized_code is not supported by the client'

Scenario: pre-authorized code is required
	When execute HTTP POST request 'https://localhost:8080/token'
	| Key           | Value                                                |
	| grant_type    | urn:ietf:params:oauth:grant-type:pre-authorized_code |
	| client_id     | fiftyNineClient                                      |
	| client_secret | password                                             |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_request'
	And JSON '$.error_description'='missing parameter pre-authorized_code'

Scenario: transaction code is required
	When execute HTTP POST request 'https://localhost:8080/token'
	| Key                 | Value                                                |
	| grant_type          | urn:ietf:params:oauth:grant-type:pre-authorized_code |
	| client_id           | sixtyClient                                          |
	| client_secret       | password                                             |
	| pre-authorized_code | code                                                 |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_request'
	And JSON '$.error_description'='missing parameter tx_code'

Scenario: pre-authorized must exists
	When execute HTTP POST request 'https://localhost:8080/token'
	| Key                  | Value                                                |
	| grant_type           | urn:ietf:params:oauth:grant-type:pre-authorized_code |
	| client_id            | fiftyNineClient                                      |
	| client_secret        | password                                             |
	| pre-authorized_code  | code                                                 |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_grant'
	And JSON '$.error_description'='either the pre-authorized code has expired or is invalid'

Scenario: transaction code of the pre-authorized code is required even if the client doesn't require it
	Given build access_token and sign with the key 'keyid'
	| Key   | Value                  |
	| sub   | otpUser                |
	| iss   | https://localhost:8080 |

	When execute HTTP POST request 'https://localhost:8080/token'
	| Key                 | Value                                                         |
	| grant_type          | urn:ietf:params:oauth:grant-type:exchange-pre-authorized_code |
	| client_id           | seventyTwoClient                                              |
	| client_secret       | password                                                      |
	| subject_token       | $access_token$                                                |
	| subject_token_type  | urn:ietf:params:oauth:token-type:access_token                 |
	| scope               | UniversityCredential                                          |

	And extract JSON from body
	And extract parameter '$.pre-authorized_code' from JSON body into 'preAuthorizedCode'

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                     | Value                                                    |
	| grant_type              | urn:ietf:params:oauth:grant-type:pre-authorized_code     |
	| client_id               | seventyThreeClient                                       |
	| client_secret           | password                                                 |
	| pre-authorized_code     | $preAuthorizedCode$                                      |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_request'
	And JSON '$.error_description'='missing parameter tx_code'

Scenario: pre-authorized code is revoked after too many invalid transaction codes
	Given build access_token and sign with the key 'keyid'
	| Key   | Value                  |
	| sub   | otpUser                |
	| iss   | https://localhost:8080 |

	When execute HTTP POST request 'https://localhost:8080/token'
	| Key                 | Value                                                         |
	| grant_type          | urn:ietf:params:oauth:grant-type:exchange-pre-authorized_code |
	| client_id           | seventyTwoClient                                              |
	| client_secret       | password                                                      |
	| subject_token       | $access_token$                                                |
	| subject_token_type  | urn:ietf:params:oauth:token-type:access_token                 |
	| scope               | UniversityCredential                                          |

	And extract JSON from body
	And extract parameter '$.pre-authorized_code' from JSON body into 'preAuthorizedCode'
	And extract the transaction code of the pre-authorized code '$preAuthorizedCode$' into 'txCode'

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                     | Value                                                    |
	| grant_type              | urn:ietf:params:oauth:grant-type:pre-authorized_code     |
	| client_id               | seventyThreeClient                                       |
	| client_secret           | password                                                 |
	| pre-authorized_code     | $preAuthorizedCode$                                      |
	| tx_code                 | invalid                                                  |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                     | Value                                                    |
	| grant_type              | urn:ietf:params:oauth:grant-type:pre-authorized_code     |
	| client_id               | seventyThreeClient                                       |
	| client_secret           | password                                                 |
	| pre-authorized_code     | $preAuthorizedCode$                                      |
	| tx_code                 | invalid                                                  |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                     | Value                                                    |
	| grant_type              | urn:ietf:params:oauth:grant-type:pre-authorized_code     |
	| client_id               | seventyThreeClient                                       |
	| client_secret           | password                                                 |
	| pre-authorized_code     | $preAuthorizedCode$                                      |
	| tx_code                 | invalid                                                  |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                     | Value                                                    |
	| grant_type              | urn:ietf:params:oauth:grant-type:pre-authorized_code     |
	| client_id               | seventyThreeClient                                       |
	| client_secret           | password                                                 |
	| pre-authorized_code     | $preAuthorizedCode$                                      |
	| tx_code                 | invalid                                                  |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                     | Value                                                    |
	| grant_type              | urn:ietf:params:oauth:grant-type:pre-authorized_code     |
	| client_id               | seventyThreeClient                                       |
	| client_secret           | password                                                 |
	| pre-authorized_code     | $preAuthorizedCode$                                      |
	| tx_code                 | invalid                                                  |

	And execute HTTP POST request 'https://localhost:8080/token'
	| Key                     | Value                                                    |
	| grant_type              | urn:ietf:params:oauth:grant-type:pre-authorized_code     |
	| client_id               | seventyThreeClient                                       |
	| client_secret           | password                                                 |
	| pre-authorized_code     | $preAuthorizedCode$                                      |
	| tx_code                 | $txCode$                                                 |

	And extract JSON from body
	Then HTTP status code equals to '400'
	And JSON '$.error'='invalid_grant'
	And JSON '$.error_description'='either the pre-authorized code has expired or is invalid'
