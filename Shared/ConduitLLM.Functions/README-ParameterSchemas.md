# Function Parameter Schemas

## Overview

A configuration can supply an example for the test dialog and validation
rules for [direct execution](../../docs/api-guides/function-resources.md).
See [agentic workflows](../../docs/api-guides/agentic-workflows.md) for
tool calls within chat.

## Schema Format

Send the schema as the `parameterSchema` JSON object in the
[Admin API](../../Services/ConduitLLM.Admin/openapi-admin.json).
The `required` array lists names that must be present. The `optional`
object contains type definitions for supplied values, including required
fields that need type checks. The top-level `example` object populates
the WebAdmin test dialog. A list of `examples` can document additional cases.

### Basic Structure

```json
{
  "required": ["param1", "param2"],
  "optional": {
    "optionalParam1": {
      "type": "string",
      "description": "Description of the parameter",
      "default": "default value"
    },
    "optionalParam2": {
      "type": "number",
      "min": 1,
      "max": 100,
      "default": 10
    }
  },
  "example": { "param1": "value1", "param2": "value2" },
  "examples": [
    {
      "name": "Example 1",
      "description": "Description of this example",
      "request": {
        "param1": "value1",
        "param2": "value2"
      }
    }
  ]
}
```

### Parameter Types

#### String
```json
{
  "type": "string",
  "description": "A text parameter",
  "pattern": "^[A-Z]{2}$",
  "default": "default value"
}
```

#### Number
```json
{
  "type": "number",
  "description": "A numeric parameter",
  "min": 1,
  "max": 100,
  "default": 10
}
```

#### Boolean
```json
{
  "type": "boolean",
  "description": "A true/false parameter",
  "default": true
}
```

#### Select (Enum)
```json
{
  "type": "select",
  "description": "Choose from predefined options",
  "options": ["option1", "option2", "option3"],
  "default": "option1"
}
```

#### Array

Array validation accepts CLR arrays and `IList` collections (including `List<T>`,
`ArrayList`, and `ReadOnlyCollection<T>`), `JsonElement` arrays, and `JsonArray`
nodes. Dictionaries and other object representations are rejected. Materialize
other `IEnumerable` values, such as sets or generators, as a list or array before
validation.

```json
{
  "type": "array",
  "description": "A list of items",
  "itemType": "string",
  "maxItems": 1200,
  "optional": true
}
```

#### Object
```json
{
  "type": "object",
  "description": "A complex nested object",
  "properties": {
    "nestedParam1": {
      "type": "string"
    },
    "nestedParam2": {
      "type": "number"
    }
  },
  "optional": true
}
```

## Exa Provider Schema Example

This example illustrates the schema format for a search configuration.

```json
{
  "required": ["query"],
  "example": { "query": "AI research papers", "numResults": 5 },
  "optional": {
    "type": {
      "type": "select",
      "description": "Search type",
      "options": ["neural", "keyword", "auto", "fast"],
      "default": "auto"
    },
    "numResults": {
      "type": "number",
      "description": "Number of results to return",
      "min": 1,
      "max": 100,
      "default": 10
    },
    "category": {
      "type": "select",
      "description": "Filter by content category",
      "options": ["news", "research paper", "github", "pdf"],
      "optional": true
    },
    "includeDomains": {
      "type": "array",
      "description": "Include only results from these domains",
      "itemType": "string",
      "maxItems": 1200,
      "optional": true
    },
    "text": {
      "type": "object",
      "description": "Enable text content extraction",
      "properties": {
        "maxCharacters": {
          "type": "number",
          "description": "Maximum characters of text to extract"
        }
      },
      "optional": true
    }
  },
  "examples": [
    {
      "name": "Simple search",
      "description": "Basic neural search",
      "request": {
        "query": "AI research papers",
        "numResults": 5
      }
    },
    {
      "name": "Domain-specific search",
      "description": "Search only on arXiv",
      "request": {
        "query": "transformer architecture",
        "includeDomains": ["arxiv.org"],
        "numResults": 10
      }
    }
  ]
}
```

## Gateway discovery

Authenticate with the virtual key as a bearer token. Call
`GET /v1/conduit/discovery/functions?purpose=Search&providerType=Exa`
to list enabled search configurations for Exa that the key may use. The
response includes a `functions` array and a `count`. Use the selected item's
`id` in `GET /v1/conduit/discovery/functions/{functionConfigurationId}/parameters`.

For example, a configuration with an `example` object can return the
following [Gateway response](../../Services/ConduitLLM.Gateway/openapi-gateway.json).

```json
{
  "function_id": 1,
  "configuration_name": "Production Exa Search",
  "provider_type": "Exa",
  "purpose": "Search",
  "parameter_schema": {
    "required": ["query"],
    "optional": { "query": { "type": "string" } },
    "example": { "query": "AI research papers" }
  },
  "example_request": { "query": "AI research papers" }
}
```

[Discovery](../../Services/ConduitLLM.Gateway/Features/Discovery/DiscoveryEndpoints.cs)
returns 404 for a missing, disabled or unauthorized configuration. Check
[function grants](../../WebAdmin/docs/VIRTUAL-KEY-MANAGEMENT.md#function-access)
before changing a stored schema.

## Validation

### Server-Side Validation

The [direct execution endpoint](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionsEndpoints.cs)
uses [FunctionParameterValidationService](Services/FunctionParameterValidationService.cs)
to check required fields, declared types, numeric bounds and allowed options
before dispatch. String `pattern` metadata is available to clients and providers.
The basic server validator does not enforce regex patterns.

CLR and JSON-bound primitives follow the same rules. Strings and booleans retain
their types, select values must be strings in the configured options, and numeric
min/max bounds are inclusive and compare decimal digits without rounding through
double. Numbers must fit the finite double range. Overflow and underflow are rejected.
Validation does not normalize or replace the submitted values.
Null and undefined values fail a declared type check. Required entries check for
presence. Add a type definition to reject a present null value.

Missing schemas skip validation. A malformed schema produces a warning and leaves
validation to the provider. A malformed field definition produces a warning for that
field while retaining other field errors and missing-required errors.

### WebAdmin integration

[TestFunctionModal](../../WebAdmin/src/components/functions/TestFunctionModal.tsx)
checks discovery access before it requests a schema. The
[Gateway client](../../WebAdmin/src/lib/gateway-api/client.ts) maps
`example_request` and `parameter_schema` to `exampleRequest` and `parameterSchema`.
The form starts with `{}` and fills in an available example unless the user
has already edited the parameters. It checks that the input is a JSON object.
The server applies the configured validation rules.

## Adding Schemas to New Providers

### Step 1: Define the Schema

Create a JSON schema based on the provider's API documentation:

```json
{
  "required": ["mandatory_param"],
  "example": { "mandatory_param": "value" },
  "optional": {
    "optional_param": {
      "type": "string",
      "description": "Description",
      "default": "default"
    }
  },
  "examples": [
    {
      "name": "Basic example",
      "request": {
        "mandatory_param": "value"
      }
    }
  ]
}
```

### Step 2: Set the schema on the configuration

Use `POST /v1/admin/function-configurations` to create a configuration or
`PATCH /v1/admin/function-configurations/{id}` to update the selected one.
Pass `parameterSchema` as an object. Multiple configurations of a single
provider can have different schemas. The [Admin writer](../../Services/ConduitLLM.Admin/Features/Functions/FunctionConfigurationWriter.cs)
handles configuration updates and [discovery invalidation](README.md#wolverine).

### Step 3: Test the schema

1. Retrieve the schema through [Gateway discovery](#gateway-discovery) with an
   authorized key and check the sample request.
2. Exercise missing fields, invalid types and boundary values in the
   [validation tests](../../Tests/ConduitLLM.Tests/Functions/Services/FunctionParameterValidationServiceTests.cs).
   Include examples that demonstrate optional fields and allowed values.
3. For WebAdmin changes, check the [test dialog](../../WebAdmin/src/components/functions/TestFunctionModal.test.tsx)
   with and without grants. An actual provider invocation can incur charges.
   Follow the [retry rules](../../docs/api-guides/function-resources.md#retrying-an-execution)
   when an earlier request may have succeeded.

## Troubleshooting

If the response has an empty schema, check the selected configuration's
`parameterSchema` and review server-side parse warnings. If a valid
request is rejected, compare field names, value types and numeric bounds
with the discovered schema. Validate JSON locally and keep sensitive
inputs out of logs and external tools.
