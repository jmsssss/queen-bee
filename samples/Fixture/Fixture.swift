import SwiftUI

@main
struct QueenBeeFixture: App {
    var body: some Scene { WindowGroup { Fixture() } }
}

struct Fixture: View {
    @State private var page = 1
    @State private var delay = false
    @State private var waiting = false
    @State private var blocked = false
    @State private var tag = ""
    var body: some View {
        NavigationStack {
            Form {
                Section("PageFlow") {
                    Text(String(page)).font(.largeTitle.monospacedDigit())
                        .accessibilityLabel(Text(String(page))).accessibilityIdentifier("page")
                    Button("下一页") {
                        guard !waiting && page < 10 else { return }
                        waiting = true
                        Task { @MainActor in
                            if delay { try? await Task.sleep(for: .seconds(4)) }
                            page += 1
                            waiting = false
                        }
                    }.accessibilityIdentifier("nextPage").disabled(waiting || page >= 10)
                    Button("重置到第 1 页") { page = 1 }.disabled(waiting)
                    Button("切换到末页") { page = 10 }.disabled(waiting)
                }
                Section("故障验证") {
                    Toggle("延迟 4 秒", isOn: $delay)
                    Button("显示遮挡弹窗") { blocked = true }
                    TextField("本机测试标签", text: $tag).accessibilityIdentifier("testTag")
                }
            }.navigationTitle("Queen Bee Fixture")
                .alert("测试遮挡", isPresented: $blocked) { Button("关闭", role: .cancel) {} }
        }
    }
}
