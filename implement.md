# PhoneBox – Implement Audit Findings and Prepare for Pull Request

## Objective

Implement the confirmed issues identified during the previous PhoneBox audit.

The audit is complete, and the following problems have been confirmed:

1. Incomplete translations across 24 supported locales.
2. Synchronous Home Assistant communication blocking JavaScript execution in the WebView.
3. Outdated and inaccurate privacy documentation.
4. An unreachable error-handling branch in `ha-voice.js`.
5. Redundant `ha-voice` checks in `StackWidgets.cs`.

The goal is to resolve these issues safely, improve the Home Assistant Voice Widget experience, and prepare the implementation for another Pull Request review.

**Important:** The previous audit did not modify any files. Start from the current repository state and inspect the relevant implementation before editing.

Do not assume that the findings' file paths or implementation details have remained unchanged.

---

## 1. Complete all translations

Fix the missing translations identified in the audit.

### Required changes

- Add `w.haVoice.controlOff` to all 24 supported locales.
- Add the missing translation for the option label:
  `Allow voice requests to Home Assistant from the phone`
- Ensure `HA_VOICE_KEYS` includes `controlOff`.
- Verify that the translation structure is consistent across every locale.

### Translation requirements

- Use natural translations appropriate for each language.
- Preserve the original meaning and intended behavior.
- Do not simply copy English strings into other languages.
- Preserve existing translation conventions and formatting.
- Do not introduce duplicate keys.
- Check interpolation variables and placeholders where applicable.
- Avoid modifying unrelated translations.

Pay special attention to Brazilian Portuguese, Vietnamese, and Greek, but validate all 24 languages.

### Validation

Run the existing i18n validation and coverage tests.

If the current test suite does not verify these specific keys across every locale, extend the existing tests appropriately.

Report the number of locales validated and any remaining translation issues.

---

## 2. Replace synchronous Home Assistant communication with an asynchronous implementation

This is the most technically important change.

### Current problem

The current `postHaVoice` implementation performs the Home Assistant request synchronously through the native JavaScript bridge.

Even if the network operation does not necessarily execute on Android's main UI thread, the synchronous `@JavascriptInterface` invocation blocks the JavaScript execution context of the WebView.

As a result, the widget may become unresponsive while waiting for Home Assistant.

### Expected behavior

Implement a genuinely asynchronous communication flow between JavaScript and Android.

The desired architecture should follow this general sequence:

1. JavaScript initiates a Home Assistant request.
2. Android receives the request through the native bridge.
3. Android dispatches the network operation to a background executor or the project's existing asynchronous infrastructure.
4. The native bridge returns immediately without waiting for the network response.
5. JavaScript remains responsive throughout the operation.
6. When the request finishes, Android returns the result to the appropriate JavaScript callback.
7. The widget updates its loading, success, or error state.

Use `evaluateJavascript` or another established mechanism if appropriate.

### Important implementation details

- Inspect the existing Dictation implementation and reuse established communication patterns where possible.
- Do not introduce unnecessary infrastructure if an existing asynchronous bridge can be reused.
- Do not block the WebView JavaScript execution context.
- Do not block Android's main thread.
- Ensure callbacks are delivered safely on the appropriate thread.
- Handle Activity destruction and WebView lifecycle changes.
- Prevent callbacks from accessing a destroyed WebView.
- Support multiple requests without mixing their responses.
- Use unique request identifiers if necessary.
- Prevent stale responses from updating a newer request.
- Handle successful responses, HTTP errors, timeouts, and unexpected exceptions.
- Ensure loading indicators and interactive controls return to their correct state after completion or failure.

### Error handling

Ensure that the JavaScript widget can distinguish between:

- Successful requests.
- Home Assistant HTTP errors.
- Connection failures.
- Timeouts.
- Invalid or unexpected responses.
- Feature disabled by configuration.

Keep the error contract consistent between the Android bridge, JavaScript widget, and .NET Agent.

Do not introduce arbitrary timeout changes or modify global networking settings unless technically necessary.

Prefer a request-specific timeout when appropriate.

### Testing

Add or update tests to verify:

- The native bridge returns without waiting for the HTTP response.
- The JavaScript execution context remains responsive.
- Multiple requests receive their own responses.
- Failed requests do not leave the widget permanently loading.
- Destroyed Activities do not receive invalid callbacks.
- Existing dictation behavior remains unaffected.

If automated Android/WebView testing is unavailable, document precisely what could not be verified and what should be tested manually.

---

## 3. Update PRIVACY.md

Correct the outdated documentation.

The current implementation has the following behavior:

- The Home Assistant voice control is disabled by default.
- The Agent rejects voice requests unless `control` is explicitly enabled.
- The response is displayed directly on the widget card.
- Voice recognition and Home Assistant communication follow the current application architecture.

Update `PRIVACY.md` to reflect the actual implementation.

Explain clearly:

- How the feature is enabled.
- What happens when it is disabled.
- How voice recognition is initiated.
- How recognized text is processed.
- How the request reaches the Agent.
- How the Agent communicates with Home Assistant.
- Where the response appears.
- How authentication credentials are handled.

Do not claim that the widget automatically enables voice requests.

Do not describe the response as a toast.

Do not make security or privacy guarantees that are not supported by the code.

Review other relevant documentation for the same outdated assumptions.

---

## 4. Clean up unreachable error handling

Review the `errorCode === 'status'` branch in `ha-voice.js`.

The audit indicates that the Agent sends `status` as a separate response property, while error codes use values such as `upstream` and `timeout`.

Verify the current response contract in `Program.cs` and the JavaScript consumer.

If the branch is genuinely unreachable:

- Remove it.
- Ensure HTTP status information is handled through the correct property.
- Preserve all existing user-facing error messages.
- Ensure unknown error codes still receive a sensible fallback message.

Do not remove any valid error handling.

---

## 5. Remove redundant stack checks

Review the special handling for `ha-voice` in `StackWidgets.cs`.

The audit indicates that the widget is already registered in `widgets.json` and recognized by `Catalog.IsWidget(...)`.

If confirmed:

- Remove redundant special-case checks.
- Keep widget registration centralized in the existing catalog mechanism.
- Verify that `ha-voice` continues to work in stacks.
- Ensure no other widget behavior changes.

Do not modify shared stack behavior unnecessarily.

---

## 6. Improve the widget's usability

While implementing the fixes, review the current interaction states of the Home Assistant Voice Widget.

Make concrete improvements only where there are identifiable usability problems.

Pay attention to:

- Disabled state when voice requests are not enabled.
- Clear indication of why the feature is unavailable.
- Loading feedback while waiting for Home Assistant.
- Preventing duplicate submissions when a request is already running.
- Displaying successful responses clearly on the card.
- Consistent error messages.
- Recovery after failed requests.
- Keeping the widget interactive during network operations.

Preserve the existing visual identity and interaction patterns of PhoneBox.

Avoid unnecessary redesigns or additional features.

---

## 7. Test and regression validation

Run the existing tests before and after implementing the changes.

At minimum:

### i18n
- Validate all 24 locales.
- Verify `HA_VOICE_KEYS`.
- Run i18n coverage tests.
- Run i18n consistency tests.

### Agent
- Run `HomeAssistantConversationTests`.
- Verify disabled and enabled voice request behavior.
- Verify HTTP errors and timeout handling.

### Android
- Run `:app:assembleDebug`.
- Run available Android tests.
- Verify asynchronous bridge behavior.

### WebView / JavaScript
- Run Playwright tests related to HA Voice and i18n.
- Verify loading and error states.
- Verify multiple requests.
- Verify that the interface remains responsive.

If Playwright remains blocked because Python is unavailable, investigate whether the existing Node.js environment can run the tests using an already-installed browser or an alternative supported configuration.

Do not install new dependencies or change project infrastructure just to bypass an environment issue without first checking the existing setup.

Do not claim a test passed unless it actually executed successfully.

---

## 8. Git and scope control

Before finishing:

- Inspect `git status`.
- Review the complete diff against the current base branch.
- Check for unrelated modifications.
- Check for generated files and accidental changes.
- Preserve unrelated user changes.
- Do not reset, discard, or overwrite existing work.
- Do not modify Git history.
- Do not create commits.
- Do not push changes.
- Do not create or update the Pull Request.

Keep the changes focused on the confirmed findings and justified usability improvements.

---

## 9. Final report

Provide a final report with:

### A. Implemented changes
Describe each issue resolved and the affected files.

### B. Translation results
Report the number of supported locales and whether every required key is present.

### C. Asynchronous implementation
Explain the new request lifecycle, callback mechanism, thread handling, and how concurrent requests are handled.

### D. Usability improvements
Describe the actual changes made to the user experience.

### E. Test results
List all commands executed and their actual results.

Separate:
- Passed
- Failed
- Not executed
- Blocked by environment

### F. Git diff summary
List modified files and explain any changes outside the expected scope.

### G. Remaining issues
Identify anything that still requires manual verification or additional work.

### H. Pull Request readiness
Give an honest assessment of whether the implementation is ready for another review.

**Final priority:** Correctness, responsiveness, translation completeness, and regression prevention. Avoid unnecessary refactoring. The implementation must be validated against the current codebase, not merely adjusted to match the previous audit report.