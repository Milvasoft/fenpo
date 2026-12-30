import FenpoCore
import SwiftUI

/// How busy the PC is: processor, memory, drives, battery and how long it has been on. Asks the PC
/// only while it is on screen.
struct PCLoadCard: View {
    @Environment(AppModel.self) private var model

    private var load: PCLoad? {
        model.pcLoad
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            LoadBar(title: Text("load.processor"), value: load.map { Text($0.processor, format: .percent.precision(.fractionLength(0))) }, fraction: load?.processor)
            LoadBar(title: Text("load.memory"), value: load.map { Text("load.used \(size($0.memoryUsed)) \(size($0.memoryTotal))") }, fraction: load?.memory)
            ForEach(load?.drives ?? []) { drive in
                LoadBar(title: Text("load.drive \(drive.id)"), value: Text("load.free \(size(drive.free))"), fraction: drive.fraction)
            }
            if let load {
                HStack(spacing: 16) {
                    if load.uptime > 0 {
                        Label("load.uptime \(duration(load.uptime))", systemImage: "clock")
                    }
                    if let battery = load.battery {
                        Label {
                            Text(Double(battery) / 100, format: .percent.precision(.fractionLength(0)))
                        } icon: {
                            Image(systemName: load.isCharging ? "battery.100percent.bolt" : "battery.75percent")
                        }
                        .accessibilityLabel(Text("load.battery \(battery)"))
                    }
                }
                .font(.footnote)
                .foregroundStyle(.textSecondary)
            }
        }
        .padding(18)
        .frame(maxWidth: .infinity, alignment: .leading)
        .fenpoCard()
        .onAppear {
            model.watchPCLoad(true)
        }
        .onDisappear {
            model.watchPCLoad(false)
        }
    }

    private func size(_ bytes: UInt64) -> String {
        ByteCountFormatter.string(fromByteCount: Int64(bytes), countStyle: .memory)
    }

    private func duration(_ seconds: Int) -> String {
        Duration.seconds(seconds).formatted(.units(allowed: [.days, .hours, .minutes], width: .abbreviated, maximumUnitCount: 2))
    }
}

/// A name, a value and how full it is.
private struct LoadBar: View {
    let title: Text
    let value: Text?
    let fraction: Double?

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                title
                    .foregroundStyle(.textPrimary)
                Spacer(minLength: 8)
                (value ?? Text(verbatim: "–"))
                    .monospacedDigit()
                    .foregroundStyle(.textSecondary)
            }
            .font(.subheadline)
            ProgressView(value: min(max(fraction ?? 0, 0), 1))
                .tint((fraction ?? 0) >= PCLoad.high ? Color.orange : Color.leaf)
                .fenpoAnimation(value: fraction)
                .accessibilityHidden(true)
        }
        .accessibilityElement(children: .combine)
    }
}

#Preview("Light · Türkçe") {
    PCLoadCard()
        .padding()
        .sampleModel()
        .preview(.light, "tr")
}

#Preview("Dark · English") {
    PCLoadCard()
        .padding()
        .sampleModel()
        .preview(.dark, "en")
}
