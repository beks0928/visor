import Foundation

/// Журналы агентов растут до сотен мегабайт. Читаются кусками, без загрузки файла в память, и с того места,
/// где остановились в прошлый раз.
enum JournalReader {
    nonisolated static let chunk = 1 << 20

    /// Отдаёт целые строки файла начиная с `offset` и возвращает место после последней целой строки.
    /// Недописанный хвост остаётся до следующего раза. nil: файл не открылся.
    nonisolated static func lines(of path: String, from offset: UInt64, _ body: (UnsafeRawBufferPointer) -> Void) -> UInt64? {
        guard let handle = FileHandle(forReadingAtPath: path) else { return nil }
        defer { try? handle.close() }
        guard (try? handle.seek(toOffset: offset)) != nil else { return nil }
        var rest = Data()
        var position = offset
        var more = true
        while more {
            // Без своего пула временные куски и разобранный JSON копились бы до конца файла.
            autoreleasepool {
                guard let data = try? handle.read(upToCount: chunk), !data.isEmpty else { more = false; return }
                let scanned = rest.count
                rest.append(data)
                var start = 0
                rest.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) in
                    guard let base = bytes.baseAddress else { return }
                    var search = scanned
                    while search < bytes.count, let found = memchr(base + search, 0x0A, bytes.count - search) {
                        let end = UnsafeRawPointer(found) - base
                        body(UnsafeRawBufferPointer(rebasing: bytes[start..<end]))
                        start = end + 1
                        search = start
                    }
                }
                if start > 0 {
                    position += UInt64(start)
                    rest = Data(rest.dropFirst(start))
                }
            }
        }
        return position
    }

    nonisolated static func contains(_ line: UnsafeRawBufferPointer, _ marker: [UInt8]) -> Bool {
        guard let base = line.baseAddress, !marker.isEmpty else { return false }
        return memmem(base, line.count, marker, marker.count) != nil
    }

    nonisolated static func size(of path: String) -> UInt64 {
        ((try? FileManager.default.attributesOfItem(atPath: path))?[.size] as? NSNumber)?.uint64Value ?? 0
    }
}
