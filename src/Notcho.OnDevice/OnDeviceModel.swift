// The system's on-device language model (FoundationModels, macOS 26 and later) for Notcho's Assistant, through a few C
// functions: FoundationModels is Swift only, with no Objective-C to bind, so .NET reaches it through this library.
// Built for macOS 14 with FoundationModels weakly linked, so it loads on every Mac Notcho runs on and says the model
// isn't there below macOS 26. Notcho's C# side is MacOnDeviceModel in the Mac head.

import Foundation
#if canImport(FoundationModels)
import FoundationModels
#endif

// What notcho_ondevice_availability answers; MacOnDeviceModel reads the same numbers.
private let availableState: Int32 = 0
private let unsupportedState: Int32 = 1
private let notEligibleState: Int32 = 2
private let intelligenceOffState: Int32 = 3
private let notReadyState: Int32 = 4

// What a callback says it is: a snapshot of the reply so far, the end, or the error that ended it.
private let snapshotEvent: Int32 = 0
private let doneEvent: Int32 = 1
private let errorEvent: Int32 = 2

// The errors an error event carries, by number; MacOnDeviceModel maps them to OnDeviceModelError.
private let errorOther: Int64 = 0
private let errorContextExceeded: Int64 = 1
private let errorAssetsUnavailable: Int64 = 2
private let errorGuardrail: Int64 = 3
private let errorUnsupportedLanguage: Int64 = 4
private let errorRateLimited: Int64 = 5
private let errorConcurrent: Int64 = 6
private let errorRefusal: Int64 = 7
private let errorUnavailable: Int64 = 8
private let errorBadRequest: Int64 = 9
private let errorCancelled: Int64 = 10

/// How a reply reaches .NET: the context it was given, what this is, the text (a snapshot, or the error's description),
/// and two numbers (the tokens in and out at the end, -1 when not known; the error's number and 0 for an error). The text
/// is only good for the length of the call.
public typealias NotchoOnDeviceCallback = @convention(c) (UnsafeMutableRawPointer?, Int32, UnsafePointer<CChar>?, Int64, Int64) -> Void

/// A request as .NET writes it: the instructions, the conversation so far and the message to answer.
private struct Request: Decodable {
    struct Turn: Decodable {
        let fromUser: Bool
        let text: String
    }

    let instructions: String?
    let history: [Turn]
    let prompt: String
    let temperature: Double?
    let maxOutputTokens: Int?
}

/// The replies under way, by the handle .NET cancels them with.
private final class Replies: @unchecked Sendable {
    static let shared = Replies()
    private let lock = NSLock()
    private var next: Int64 = 1
    private var tasks: [Int64: Task<Void, Never>] = [:]

    func add(_ start: (Int64) -> Task<Void, Never>) -> Int64 {
        lock.lock()
        defer { lock.unlock() }
        let handle = next
        next += 1
        tasks[handle] = start(handle)
        return handle
    }

    func remove(_ handle: Int64) {
        lock.lock()
        tasks[handle] = nil
        lock.unlock()
    }

    func cancel(_ handle: Int64) {
        lock.lock()
        let task = tasks[handle]
        lock.unlock()
        task?.cancel()
    }
}

/// Whether the model can be used now, or why not.
@_cdecl("notcho_ondevice_availability")
public func notchoOnDeviceAvailability() -> Int32 {
    #if canImport(FoundationModels)
    if #available(macOS 26.0, *) {
        switch SystemLanguageModel.default.availability {
        case .available:
            return availableState
        case .unavailable(.deviceNotEligible):
            return notEligibleState
        case .unavailable(.appleIntelligenceNotEnabled):
            return intelligenceOffState
        case .unavailable(.modelNotReady):
            return notReadyState
        case .unavailable:
            return notReadyState
        }
    }
    #endif
    return unsupportedState
}

/// The tokens the model takes in all, instructions, conversation and reply together; 0 where there's no model.
@_cdecl("notcho_ondevice_context_size")
public func notchoOnDeviceContextSize() -> Int32 {
    #if canImport(FoundationModels)
    if #available(macOS 26.0, *) {
        return Int32(clamping: SystemLanguageModel.default.contextSize)
    }
    #endif
    return 0
}

/// Starts a reply to the request (UTF-8 JSON) and returns its handle. The callback is called from another thread with
/// each snapshot, then exactly once with the end or an error (a cancelled one too), after which it's never called again.
@_cdecl("notcho_ondevice_respond")
public func notchoOnDeviceRespond(_ json: UnsafePointer<CChar>, _ context: UnsafeMutableRawPointer?, _ callback: NotchoOnDeviceCallback) -> Int64 {
    let data = Data(String(cString: json).utf8)
    let box = UnsafeSendable(context: context, callback: callback)
    return Replies.shared.add { handle in
        Task.detached {
            await respond(data, box)
            Replies.shared.remove(handle)
        }
    }
}

/// Stops a reply under way; its callback then says it was cancelled. Nothing happens for one that's over.
@_cdecl("notcho_ondevice_cancel")
public func notchoOnDeviceCancel(_ handle: Int64) {
    Replies.shared.cancel(handle)
}

/// The context and callback .NET gave, carried into the task (a raw pointer isn't Sendable; .NET keeps it alive until
/// the last call).
private struct UnsafeSendable: @unchecked Sendable {
    let context: UnsafeMutableRawPointer?
    let callback: NotchoOnDeviceCallback

    func send(_ kind: Int32, _ text: String?, _ a: Int64, _ b: Int64) {
        if let text {
            text.withCString { callback(context, kind, $0, a, b) }
        } else {
            callback(context, kind, nil, a, b)
        }
    }
}

private func respond(_ data: Data, _ out: UnsafeSendable) async {
    let request: Request
    do {
        request = try JSONDecoder().decode(Request.self, from: data)
    } catch {
        out.send(errorEvent, "\(error)", errorBadRequest, 0)
        return
    }
    #if canImport(FoundationModels)
    if #available(macOS 26.0, *) {
        await respond(request, out)
        return
    }
    #endif
    out.send(errorEvent, "The on-device model needs macOS 26 or later.", errorUnavailable, 0)
}

#if canImport(FoundationModels)
@available(macOS 26.0, *)
private func respond(_ request: Request, _ out: UnsafeSendable) async {
    let model = SystemLanguageModel.default
    guard case .available = model.availability else {
        out.send(errorEvent, "The on-device model isn't available.", errorUnavailable, 0)
        return
    }

    // The conversation so far as the session's transcript, so the model sees it as its own turns, not as quoted text.
    var entries: [Transcript.Entry] = []
    if let instructions = request.instructions, !instructions.isEmpty {
        entries.append(.instructions(Transcript.Instructions(segments: [.text(Transcript.TextSegment(content: instructions))], toolDefinitions: [])))
    }
    for turn in request.history {
        let segments: [Transcript.Segment] = [.text(Transcript.TextSegment(content: turn.text))]
        entries.append(turn.fromUser
            ? .prompt(Transcript.Prompt(segments: segments))
            : .response(Transcript.Response(assetIDs: [], segments: segments)))
    }
    let session = LanguageModelSession(model: model, tools: [], transcript: Transcript(entries: entries))
    let options = GenerationOptions(temperature: request.temperature, maximumResponseTokens: request.maxOutputTokens)

    var inputTokens: Int64 = -1
    var outputTokens: Int64 = -1
    do {
        let stream = session.streamResponse(to: request.prompt, options: options)
        for try await snapshot in stream {
            try Task.checkCancellation()
            out.send(snapshotEvent, snapshot.content, 0, 0)
            if #available(macOS 27.0, *) {
                inputTokens = Int64(snapshot.usage.input.totalTokenCount)
                outputTokens = Int64(snapshot.usage.output.totalTokenCount)
            }
        }
        try Task.checkCancellation()
        if inputTokens <= 0, #available(macOS 26.4, *) {
            // Counted from the transcript where the stream doesn't say: everything before the reply, then the reply.
            let all = Array(session.transcript)
            let reply = all.last.map { [$0] } ?? []
            let total = try await model.tokenCount(for: all)
            let replied = try await model.tokenCount(for: reply)
            inputTokens = Int64(total - replied)
            outputTokens = Int64(replied)
        }
        out.send(doneEvent, nil, inputTokens, outputTokens)
    } catch is CancellationError {
        out.send(errorEvent, "Cancelled.", errorCancelled, 0)
    } catch {
        out.send(errorEvent, error.localizedDescription, Task.isCancelled ? errorCancelled : code(of: error), 0)
    }
}

/// The number for an error, from the errors of macOS 27 and of macOS 26 (which 27 still throws for some).
@available(macOS 26.0, *)
private func code(of error: Error) -> Int64 {
    if #available(macOS 27.0, *), let error = error as? LanguageModelError {
        switch error {
        case .contextSizeExceeded: return errorContextExceeded
        case .rateLimited: return errorRateLimited
        case .guardrailViolation: return errorGuardrail
        case .refusal: return errorRefusal
        case .unsupportedLanguageOrLocale: return errorUnsupportedLanguage
        default: return errorOther
        }
    }
    if let error = error as? LanguageModelSession.GenerationError {
        switch error {
        case .exceededContextWindowSize: return errorContextExceeded
        case .assetsUnavailable: return errorAssetsUnavailable
        case .guardrailViolation: return errorGuardrail
        case .unsupportedLanguageOrLocale: return errorUnsupportedLanguage
        case .rateLimited: return errorRateLimited
        case .concurrentRequests: return errorConcurrent
        case .refusal: return errorRefusal
        default: return errorOther
        }
    }
    return errorOther
}
#endif
