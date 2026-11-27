# Graph Report - AudioShare  (2026-11-27)

## Corpus Check
- 11 files · ~4,525 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 156 nodes · 251 edges · 7 communities (6 shown, 1 thin omitted)
- Extraction: 98% EXTRACTED · 2% INFERRED · 0% AMBIGUOUS · INFERRED: 6 edges (avg confidence: 0.85)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- Audio Routing Engine
- Ring Buffer & Formats
- App Entry & Namespaces
- WPF Layout & Controls
- Project Configuration
- DeviceEnumeration
- MuteStatePersistence

## God Nodes (most connected - your core abstractions)
1. `Window` - 18 edges
2. `OutputChannel` - 17 edges
3. `AudioRoutingEngine` - 17 edges
4. `RingBufferProvider` - 17 edges
5. `MainWindow` - 15 edges
6. `DeviceEnumeration` - 8 edges
7. `FloatVolumeProvider` - 7 edges
8. `FormatPassthroughProvider` - 7 edges
9. `DeviceInfo` - 7 edges
10. `TextBlock` - 7 edges

## Surprising Connections (you probably didn't know these)
- `MainWindow` --inherits--> `Window`  [EXTRACTED]
  MainWindow.xaml.cs → MainWindow.xaml
- `App` --inherits--> `Application`  [EXTRACTED]
  App.xaml.cs → App.xaml

## Import Cycles
- None detected.

## Communities (7 total, 1 thin omitted)

### Community 0 - "Audio Routing Engine"
Cohesion: 0.09
Nodes (11): AudioRoutingEngine, ChannelA, ChannelB, IsRunning, OutputChannel, Device, Label, RingBuffer (+3 more)

### Community 1 - "Ring Buffer & Formats"
Cohesion: 0.08
Nodes (17): FloatVolumeProvider, Volume, WaveFormat, FormatPassthroughProvider, WaveFormat, RingBufferProvider, BufferedBytes, BufferedMs (+9 more)

### Community 2 - "App Entry & Namespaces"
Cohesion: 0.10
Nodes (3): Application, App, AudioShare

### Community 4 - "WPF Layout & Controls"
Cohesion: 0.13
Nodes (18): CmbA, CmbB, CmbSource, SliderDelayA, SliderDelayB, SliderVolA, SliderVolB, TxtBufA (+10 more)

### Community 5 - "Project Configuration"
Cohesion: 0.50
Nodes (3): net8.0-windows, NAudio (2.2.1), Microsoft.NET.Sdk

### Community 6 - "DeviceEnumeration"
Cohesion: 0.13
Nodes (8): DeviceEnumeration, DeviceInfo, Device, Name, BtnRefresh, BtnToggle, MainWindow, Button

## Knowledge Gaps
- **25 isolated node(s):** `Label`, `Device`, `RingBuffer`, `TotalRead`, `Volume` (+20 more)
  These have ≤1 connection - possible missing edges. (Counts symbols only; 60 node(s) total have ≤1 connection when file, concept and rationale nodes are included.)
- **1 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `MainWindow` connect `DeviceEnumeration` to `App Entry & Namespaces`, `WPF Layout & Controls`?**
  _High betweenness centrality (0.319) - this node is a cross-community bridge._
- **What connects `Label`, `Device`, `RingBuffer` to the rest of the system?**
  _25 weakly-connected nodes found - possible missing edges._
- **Should `Audio Routing Engine` be split into smaller, more focused modules?**
  _Cohesion score 0.08870967741935484 - nodes in this community are weakly interconnected._
- **Why does `Window` connect `WPF Layout & Controls` to `DeviceEnumeration`?**
  _High betweenness centrality (0.193) - this node is a cross-community bridge._
- **Should `Ring Buffer & Formats` be split into smaller, more focused modules?**
  _Cohesion score 0.0784313725490196 - nodes in this community are weakly interconnected._
- **Should `App Entry & Namespaces` be split into smaller, more focused modules?**
  _Cohesion score 0.10256410256410256 - nodes in this community are weakly interconnected._
- **Should `WPF Layout & Controls` be split into smaller, more focused modules?**
  _Cohesion score 0.13405797101449277 - nodes in this community are weakly interconnected._