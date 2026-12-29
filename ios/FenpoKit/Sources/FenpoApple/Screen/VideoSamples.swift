#if os(iOS)
import CoreMedia
import Foundation

/// Core Media objects for the pictures of the PC's screen.
enum VideoSamples {
    /// Longest side accepted; the PC sends at most 1920.
    private static let longestSide: Int32 = 4_096

    /// The format of an H.264 stream; `nil` when the parameter sets make no sense.
    /// - Parameters:
    ///   - sps: Sequence parameter set.
    ///   - pps: Picture parameter set.
    static func format(sps: [UInt8], pps: [UInt8]) -> CMVideoFormatDescription? {
        var format: CMFormatDescription?
        let status = sps.withUnsafeBufferPointer { sps -> OSStatus in
            pps.withUnsafeBufferPointer { pps -> OSStatus in
                guard let spsStart = sps.baseAddress, let ppsStart = pps.baseAddress else {
                    return kCMFormatDescriptionError_InvalidParameter
                }
                let pointers = [spsStart, ppsStart]
                let sizes = [sps.count, pps.count]
                return CMVideoFormatDescriptionCreateFromH264ParameterSets(
                    allocator: kCFAllocatorDefault,
                    parameterSetCount: 2,
                    parameterSetPointers: pointers,
                    parameterSetSizes: sizes,
                    nalUnitHeaderLength: 4,
                    formatDescriptionOut: &format
                )
            }
        }
        guard status == noErr, let format else {
            return nil
        }
        let size = CMVideoFormatDescriptionGetDimensions(format)
        guard size.width > 0, size.height > 0, size.width <= longestSide, size.height <= longestSide else {
            return nil
        }
        return format
    }

    /// A picture that is shown as soon as it is decoded.
    /// - Parameters:
    ///   - bytes: NAL units with their length in front.
    ///   - format: From `format(sps:pps:)`.
    ///   - isKeyFrame: It needs no picture before it.
    static func sample(_ bytes: [UInt8], format: CMVideoFormatDescription, isKeyFrame: Bool) -> CMSampleBuffer? {
        var block: CMBlockBuffer?
        guard CMBlockBufferCreateWithMemoryBlock(
            allocator: kCFAllocatorDefault,
            memoryBlock: nil,
            blockLength: bytes.count,
            blockAllocator: kCFAllocatorDefault,
            customBlockSource: nil,
            offsetToData: 0,
            dataLength: bytes.count,
            flags: kCMBlockBufferAssureMemoryNowFlag,
            blockBufferOut: &block
        ) == kCMBlockBufferNoErr, let block else {
            return nil
        }
        let copied = bytes.withUnsafeBytes { raw -> OSStatus in
            guard let start = raw.baseAddress else {
                return kCMBlockBufferBadPointerParameterErr
            }
            return CMBlockBufferReplaceDataBytes(with: start, blockBuffer: block, offsetIntoDestination: 0, dataLength: raw.count)
        }
        guard copied == kCMBlockBufferNoErr else {
            return nil
        }
        var sample: CMSampleBuffer?
        var size = bytes.count
        guard CMSampleBufferCreateReady(
            allocator: kCFAllocatorDefault,
            dataBuffer: block,
            formatDescription: format,
            sampleCount: 1,
            sampleTimingEntryCount: 0,
            sampleTimingArray: nil,
            sampleSizeEntryCount: 1,
            sampleSizeArray: &size,
            sampleBufferOut: &sample
        ) == noErr, let sample else {
            return nil
        }
        if let list = CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: true), CFArrayGetCount(list) > 0 {
            let attachments = unsafeBitCast(CFArrayGetValueAtIndex(list, 0), to: CFMutableDictionary.self)
            mark(kCMSampleAttachmentKey_DisplayImmediately, in: attachments)
            if !isKeyFrame {
                mark(kCMSampleAttachmentKey_NotSync, in: attachments)
            }
        }
        return sample
    }

    private static func mark(_ key: CFString, in attachments: CFMutableDictionary) {
        CFDictionarySetValue(attachments, Unmanaged.passUnretained(key).toOpaque(), Unmanaged.passUnretained(kCFBooleanTrue).toOpaque())
    }
}
#endif
