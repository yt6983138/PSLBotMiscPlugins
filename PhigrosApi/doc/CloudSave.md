# POST /phiApi/CloudSave/GetSaveIndexes
## Requirements
### Headers
Content-Type: text/plain
### Body
User's phigros token.
## Responses
### Success
```
< HTTP/1.1 200 OK
< Content-Type: application/json; charset=utf-8
< Date: Sat, 10 Aug 2024 13:22:37 GMT
< Server: Kestrel
< Transfer-Encoding: chunked
<
{
    "success": true,
    "data": [
        {
            "modificationTime": "2025-07-13T01:39:07.313Z",
            "index": 0
        },
        ...
    ]
}
```
### Failure
```
< HTTP/1.1 422 Unprocessable Entity
< Content-Type: application/json; charset=utf-8
< Date: Sat, 10 Aug 2024 03:32:58 GMT
< Server: Kestrel
< Transfer-Encoding: chunked
<
{
    "success": false,
    "data": {
        "code": [error code in int],
        "codeName": [error code name],
        "message": [error message]
    }
}
```
# POST /phiApi/CloudSave/GetSaveData
## Requirements
### Query
index=[0..], this option is the index got from POST /api/CloudSave/GetSaveIndexes. 0 is always latest and the default value.
### Headers
Content-Type: text/plain
### Body
User's phigros token.
## Responses
### Success
```
< HTTP/1.1 200 OK
< Content-Type: application/json; charset=utf-8
< Date: Sat, 10 Aug 2024 13:31:55 GMT
< Server: Kestrel
< Transfer-Encoding: chunked
<
{
  "success": true,
  "data": {
    "progress": {
      "version": 6,
      "isFirstRun": true,
      "legacyChapterFinished": false,
      "alreadyShowCollectionTip": true,
      "alreadyShowAutoUnlockINTip": false,
      "gameCompleted": "",
      "songUpdateInfo": 4,
      "challengeModeRank": {
        "rawCode": 0,
        "rank": 0,
        "level": 0,
        "hasEverDone": false
      },
      "money": {
        "kiB": 0,
        "miB": 32,
        "giB": 0,
        "tiB": 0,
        "piB": 0
      },
      "unlockFlagOfSpasmodic": 0,
      "unlockFlagOfIgallta": 0,
      "unlockFlagOfRrharil": 0,
      "flagOfSongRecordKey": 0,
      "node2": {
        "randomVersionUnlocked": 0,
        "node3": {
          "chapter8UnlockFlag": 0,
          "chapter8SongUnlockFlag": 0,
          "node4": {
            "flagOfSongRecordKeyTakumi": 0,
            "node5": {
              "chapter9UnlockFlag": 0,
              "chapter9SongUnlockFlag": 0,
              "chapter9SecretChallengeLifeTier": 0,
              "chapter9SecretChallengeSelectedLifeTier": 0,
              "chapter9SecretPassword": "0",
              "node6": {
                "chapter9Phase2SongUnlockFlag": 0,
                "chapter9Phase2UnlockFlag": 0,
                "chapter9Phase2Step": 0
              }
            }
          }
        }
      }
    },
    "settings": {
      "version": 1,
      "chordSupport": true,
      "fcApIndicatorOn": false,
      "enableHitSound": true,
      "lowResolutionModeOn": false,
      "deviceName": "Galaxy S21 5G",
      "backgroundBrightness": 0.75,
      "musicVolume": 1,
      "effectVolume": 1,
      "hitSoundVolume": 1,
      "soundOffset": 0.09,
      "noteScale": 1
    },
    "gameUserInfo": {
      "version": 1,
      "showUserId": false,
      "intro": "There is a self-introduction, write something just like:\r\nTwitter: @Phigros_PGS\r\nYouTube: Pigeon Games\r\n\r\nHope you have fun in Phigros.\r\nBest regards,\r\nPigeon Games",
      "avatarId": "Introduction",
      "backgroundId": "Introduction"
    },
    "playerInfo": {
      "nickName": "static_void3",
      "userName": "2qpwxg81m3uxku0q94tp9vzlo",
      "objectId": "[Redacted]",
      "creationTime": "2025-07-13T01:28:09.067Z",
      "modificationTime": "2025-07-16T07:26:42.298Z"
    },
    "summary": {
      "saveVersion": 6,
      "gameVersion": 129,
      "rks": 0,
      "challenge": {
        "rawCode": 0,
        "rank": 0,
        "level": 0,
        "hasEverDone": false
      },
      "avatar": "Introduction",
      "ezPlayRecord": {
        "clearedCount": 0,
        "fullComboCount": 0,
        "phiCount": 0
      },
      "hdPlayRecord": {
        "clearedCount": 1,
        "fullComboCount": 0,
        "phiCount": 0
      },
      "inPlayRecord": {
        "clearedCount": 0,
        "fullComboCount": 0,
        "phiCount": 0
      },
      "atPlayRecord": {
        "clearedCount": 0,
        "fullComboCount": 0,
        "phiCount": 0
      }
    }
  }
}
```
### Failure
```
< HTTP/1.1 422 Unprocessable Entity
< Content-Type: application/json; charset=utf-8
< Date: Sat, 10 Aug 2024 03:32:58 GMT
< Server: Kestrel
< Transfer-Encoding: chunked
<
{
    "success": false,
    "data": {
        "code": [error code in int],
        "codeName": [error code name],
        "message": [error message]
    }
}
```
# POST /phiApi/CloudSave/GetRecords
## Requirements
### Query
index=[0..], this option is the index got from POST /api/CloudSave/GetSaveIndexes. 0 is always latest and the default value.
### Headers
Content-Type: text/plain
### Body
User's phigros token.
## Responses
### Success
```
< HTTP/1.1 200 OK
< Content-Type: application/json; charset=utf-8
< Date: Sat, 10 Aug 2024 13:32:39 GMT
< Server: Kestrel
< Transfer-Encoding: chunked
<
{
  "success": true,
  "data": [
    {
      "score": {
        "score": 882009,
        "accuracy": 95.31896209716797,
        "id": "ENERGYSYNERGYMATRIX.Tanchiky",
        "difficulty": 1,
        "isFc": false,
        "status": 5
      },
      "chartConstant": 11.5,
      "name": "ENERGY SYNERGY MATRIX",
      "rks": 9.231908692749615
    },
    ...
  ]
}
```
### Failure
```
< HTTP/1.1 422 Unprocessable Entity
< Content-Type: application/json; charset=utf-8
< Date: Sat, 10 Aug 2024 03:32:58 GMT
< Server: Kestrel
< Transfer-Encoding: chunked
<
{
    "success": false,
    "data": {
        "code": [error code in int],
        "codeName": [error code name],
        "message": [error message]
    }
}
```
# POST /phiApi/CloudSave/GetDecryptedZip
## Requirements
### Query
index=[0..], this option is the index got from POST /api/CloudSave/GetSaveIndexes. 0 is always latest and the default value.
### Headers
Content-Type: text/plain
### Body
User's phigros token.
## Responses
### Success
```
< HTTP/1.1 200 OK
< Content-Length: 10369
< Content-Type: application/zip
< Date: Sat, 10 Aug 2024 13:34:23 GMT
< Server: Kestrel
<
[Zip binary output]
```
The zip contains following files: user, settings, gameProgress, gameRecord, and gameKey.
### Failure
```
< HTTP/1.1 422 Unprocessable Entity
< Content-Type: application/json; charset=utf-8
< Date: Sat, 10 Aug 2024 03:32:58 GMT
< Server: Kestrel
< Transfer-Encoding: chunked
<
{
    "success": false,
    "data": {
        "code": [error code in int],
        "codeName": [error code name],
        "message": [error message]
    }
}
```