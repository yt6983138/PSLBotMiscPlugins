
# GameProgressNodeVersion5


## Properties

Name | Type
------------ | -------------
`chapter9UnlockFlag` | number
`chapter9SongUnlockFlag` | number
`chapter9SecretChallengeLifeTier` | [ChallengeLevel](ChallengeLevel.md)
`chapter9SecretChallengeSelectedLifeTier` | [ChallengeLevel](ChallengeLevel.md)
`chapter9SecretPassword` | string
`node6` | [GameProgressNodeVersion6](GameProgressNodeVersion6.md)

## Example

```typescript
import type { GameProgressNodeVersion5 } from ''

// TODO: Update the object below with actual values
const example = {
  "chapter9UnlockFlag": null,
  "chapter9SongUnlockFlag": null,
  "chapter9SecretChallengeLifeTier": null,
  "chapter9SecretChallengeSelectedLifeTier": null,
  "chapter9SecretPassword": null,
  "node6": null,
} satisfies GameProgressNodeVersion5

console.log(example)

// Convert the instance to a JSON string
const exampleJSON: string = JSON.stringify(example)
console.log(exampleJSON)

// Parse the JSON string back to an object
const exampleParsed = JSON.parse(exampleJSON) as GameProgressNodeVersion5
console.log(exampleParsed)
```

[[Back to top]](#) [[Back to API list]](../README.md#api-endpoints) [[Back to Model list]](../README.md#models) [[Back to README]](../README.md)


