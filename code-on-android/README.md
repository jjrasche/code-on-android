# Code on Android

Android-only AI-driven development environment. No desktop IDE required.

## Concept

**Shell App** (bulletproof orchestrator)
- Manages git operations
- Triggers builds
- Handles APK signing/installation
- Captures logs
- Claude API integration
- Never gets modified

**Payload App** (evolves)
- Your actual application (Kotlin/Java for full native access)
- Gets rebuilt/redeployed by shell
- Can break without killing the system

## Flow

```
Voice input → Claude modifies source → build triggered →
APK installed → logs captured → sent to Claude → repeat
```

## Build Approach Tradeoffs

| Approach | Build Time | Complexity | Flexibility |
|----------|-----------|------------|-------------|
| Cloud (GitHub Actions) | 2-5 min | Low | Full native Android |
| Termux | 1-3 min | Medium | Full native Android |
| Embedded tools | 30-60s | High | Native but fragile |
| Interpreted layer | Instant | Medium | Constrained to interpreter |

## Decision

**Kotlin/Java** - Required for full native Android API access. Rules out interpreted layer.

**Cloud builds (v1)** - Simplest to implement. If going off-device for versioning (git), might as well use GitHub Actions for builds.

**On-device builds (v2)** - Termux path for offline capability and faster iteration once v1 proves the concept.

## Architecture Notes

- Shell app must be able to swap build backends (cloud → Termux → embedded)
- Two-APK model: shell never changes, payload always changes
- Git history enables rollback if Claude breaks the build
- Watchdog/circuit breaker for auto-revert after N failed builds

## Reusable from AmbientAI

**TTS:** `core/tts/TextToSpeechService.kt`
- Android built-in TextToSpeech
- Coroutine-based speak() with auto-init
- ~30 lines, copy directly

**STT:** `core/stt/DeepgramSttService.kt`
- Deepgram WebSocket streaming API
- Real-time partial + final transcripts
- VAD timeout (8s silence = finalize)
- Requires DEEPGRAM_API_KEY in BuildConfig

**Audio feedback:** `core/audio/AudioFeedbackService.kt`
- Start/stop tones for recording

---

## AI Development Protocol (TDD)

Apply E2E-First TDD to shell app development.

### Test Scenarios

**1. Voice Input Capture**
```
Scenario: Voice input transcribed
Given microphone permission granted
When user speaks "add a button"
Then DeepgramSttService returns "add a button"
And transcript is available for Claude
```

**2. Claude Code Modification**
```
Scenario: Claude modifies source files
Given payload repo is cloned locally
And user intent is "add a settings button"
When request sent to Claude API
Then Claude returns file edits
And edits are applied to local source
And changes are committed to git
```

**3. Cloud Build Trigger**
```
Scenario: GitHub Actions build triggered
Given source changes committed and pushed
When build is triggered via GitHub API
Then workflow run ID is returned
And polling shows "completed" status
And artifact (APK) is available for download
```

**4. APK Install**
```
Scenario: Built APK installed on device
Given APK artifact downloaded
When install triggered via PackageInstaller
Then user sees system install prompt
And after approval, app is installed
```

**5. Log Capture for Iteration**
```
Scenario: Logs sent to Claude for debugging
Given payload app installed and running
When app crashes or misbehaves
Then logcat output captured
And logs sent to Claude with error context
And Claude suggests fixes
```

**6. Full Loop E2E**
```
Scenario: Voice-driven feature implementation
Given payload repo cloned and shell app running
When user says "add dark mode toggle"
Then STT transcribes intent
And Claude modifies source files
And build triggers and completes
And APK downloads and installs
And user hears TTS confirmation
```

### Test Infrastructure Needed

- **STT simulator** - inject text without speaking (like AmbientAI's debug API)
- **Mock Claude API** - for fast unit tests
- **Build status polling** - verify GitHub Actions integration
- **Install verification** - confirm APK installed successfully

---

## Open Questions

- Deepgram API key management
- Claude API key management
- GitHub token for Actions API
