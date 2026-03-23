# CDB.exe Runbook for Investigating Huge Memory Allocation in a .NET C# Application from a `.dmp` File

## Purpose

This guide explains how to use **CDB.exe** to investigate a **huge memory allocation**, **memory growth**, **OutOfMemoryException**, **large object retention**, or **heap fragmentation** problem in a **.NET C# application** when all you have is a **dump file (`.dmp`)**.

The guide is written for **offline dump analysis** and is especially focused on:

- Very large managed allocations
- Large arrays, strings, buffers, images, JSON payloads, and collections
- LOH (Large Object Heap) growth
- Memory fragmentation
- Memory pinned by handles or interop
- Native memory growth that looks like a .NET leak
- Capturing the thread or code path responsible for the allocation pressure

---

## What You Need

### Required software

Install the latest **Debugging Tools for Windows** so you have:

- `cdb.exe`
- `dbgeng.dll`
- symbol support
- the Windows debugger extensions

Typical install locations are similar to:

```text
C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe
C:\Program Files (x86)\Windows Kits\10\Debuggers\x86\cdb.exe
```

### Match debugger bitness to the dump

Use:

- **x64 CDB** for a **64-bit** process dump
- **x86 CDB** for a **32-bit** process dump

If you use the wrong debugger architecture, SOS/DAC loading and memory inspection often fail or become misleading.

### Files that help a lot

Best case:

- the `.dmp` file
- your application binaries (`.exe`, `.dll`)
- matching `.pdb` files for your app
- access to Microsoft public symbols
- exact matching runtime files for the CLR/CoreCLR version captured in the dump

---

## Important Dump-Type Caveat

For memory problems, **dump quality matters**.

### Best dump types for memory analysis

Prefer one of these:

- **Dump with heap**
- **Full user-mode dump**
- A dump collected specifically for memory analysis

### Why minidumps can be insufficient

A small minidump often does **not** contain enough heap memory to inspect:

- actual object instances
- full managed heap contents
- object graphs
- GC roots
- fragmentation patterns
- large arrays or strings

You may still get useful results such as:

- process architecture
- loaded modules
- exception information
- thread stacks
- some heap summaries

But for real managed heap analysis, a minimal dump may be too small.

### Rule of thumb

If commands like these fail or return incomplete data:

```text
!dumpheap -stat
!gcroot <address>
!do <address>
!eeheap -gc
```

then your dump probably lacks enough heap content for full memory analysis.

---

## When CDB Is a Good Choice

CDB uses the same debugger engine family as WinDbg, but it is simpler for:

- automation
- repeatable command scripts
- piping command output into logs
- agent-driven debugging workflows

CDB is especially useful when you want to run a deterministic sequence of commands on many dumps.

---

## High-Level Investigation Strategy

When troubleshooting huge memory allocation in .NET from a dump, answer these questions in order:

1. **Did the process really fail due to managed memory pressure?**
2. **Is the memory mostly managed or mostly native?**
3. **Which managed types consume the most memory?**
4. **Are the large allocations on the LOH?**
5. **Which objects are keeping those large allocations alive?**
6. **Which thread or stack was active when the failure happened?**
7. **Is this a retention/leak issue, fragmentation, pinning, or just a legitimate large working set?**

---

## Start CDB and Open the Dump

### Minimal open

```bat
cdb.exe -z C:\Dumps\AppCrash.dmp
```

### Better open with symbols and image path

```bat
cdb.exe -z C:\Dumps\AppCrash.dmp -y srv*C:\Symbols*https://msdl.microsoft.com/download/symbols -i C:\BuildOutput\App
```

### Parameter meaning

- `-z` = open dump file
- `-y` = symbol path
- `-i` = executable image path, useful when the dump does not include enough image information

---

## First Commands to Run in CDB

After CDB opens the dump, start with these commands:

```text
.symfix
.sympath+ C:\MySymbols
.reload /f
lm
.ecxr
.exr -1
!analyze -v
```

### What these do

- `.symfix` sets a reasonable default symbol path using Microsoft public symbols
- `.sympath+ C:\MySymbols` appends your private symbol folder
- `.reload /f` forces symbol reload
- `lm` lists loaded modules
- `.ecxr` switches to the exception context record, very important if the dump was captured on an exception
- `.exr -1` shows the last exception record
- `!analyze -v` gives a general first-pass summary

### Good signs

You want to see:

- your application modules loaded correctly
- correct CLR/CoreCLR modules present
- symbols resolving cleanly
- exception details such as `System.OutOfMemoryException`, access violation, or secondary crash caused by memory pressure

---

## Identify Whether the Process Is .NET Framework or .NET / .NET Core

Run:

```text
lm
```

Look for one of these module patterns:

### .NET Framework

Typical modules:

```text
clr
mscorwks
mscorlib
```

### .NET Core / .NET 5+ / .NET 6+ / .NET 8+

Typical modules:

```text
coreclr
System.Private.CoreLib
hostpolicy
```

This matters because SOS loading may differ slightly.

---

## Load SOS

### Usual first attempt for .NET Framework

```text
.loadby sos clr
```

### Usual first attempt for .NET Core / .NET 5+

```text
.loadby sos coreclr
```

### Note on WinDbg Store installation

If you installed WinDbg from the Microsoft Store, the SOS extension is loaded automatically when the dump is opened. You may still want to run `.loadby sos coreclr` explicitly to confirm it is active, but do not be alarmed if the command reports it is already loaded.

### Verify SOS is working

Run:

```text
!threads
```

If SOS is loaded properly, you should get managed thread information instead of an extension-load error.

### If `.loadby` fails

Try these checks:

```text
lm m clr
lm m coreclr
.chain
```

If necessary, load SOS manually from the exact runtime folder that matches the dump:

```text
.load C:\Path\To\sos.dll
```

If managed commands still fail, the usual causes are:

- wrong debugger bitness
- missing or mismatched DAC/runtime files
- dump too small
- incompatible debugger/runtime combination

---

## Fast Triage: Was This Really an OOM or Huge Allocation Problem?

Run:

```text
.exr -1
!threads
~*e !clrstack
```

### What to look for

- `System.OutOfMemoryException`
- many threads blocked waiting for GC or allocation-related work
- application stack frames involving serialization, buffering, image processing, caching, EF materialization, JSON parsing, decompression, or huge LINQ projections

### Important nuance

A process can have huge memory usage **without** throwing `OutOfMemoryException` yet. It may instead crash later due to:

- access violation
- watchdog timeout
- kill by external monitor
- container/job object memory limit
- IIS recycle
- service termination after memory threshold breach

So do not stop if the exception is not OOM.

---

## Determine Whether Memory Is Managed or Native

This is one of the most important steps.

Run:

```text
!address -summary
!eeheap -gc
```

### Interpret `!address -summary`

This gives a coarse breakdown of virtual memory usage.

You are trying to distinguish:

- **managed GC heaps** are huge
- **native heaps / private allocations / mapped regions** are huge
- **loader / JIT / stacks / memory-mapped files** dominate usage

### Interpret `!eeheap -gc`

This shows managed GC heap segments.

Look for:

- total size of managed heaps
- number of heap segments
- whether the **LOH** is very large
- whether there are many server GC heaps

### Decision point

If `!address -summary` shows enormous memory but `!eeheap -gc` is relatively small, your problem is probably **native memory**, not managed heap growth.

If `!eeheap -gc` itself is huge, continue with managed heap investigation.

---

## Check Managed Heap Size and Composition

Run:

```text
!dumpheap -stat
```

This is usually the single most valuable command in managed memory analysis.

### What it shows

A grouped summary by type:

- MethodTable
- object count
- total bytes
- type name

### What to look for first

Sort mentally by total bytes and focus on types such as:

- `System.Byte[]`
- `System.Char[]`
- `System.String`
- `System.Object[]`
- `System.Int32[]`
- `System.Collections.Generic.Dictionary<...>`
- `System.Collections.Generic.List<...>`
- DataTable/DataRow related types
- ORM materialization containers
- caching objects
- custom domain objects with very large counts

### Typical interpretations

#### Huge `System.Byte[]`

Often means:

- large file buffers
- HTTP request/response buffering
- image or PDF processing
- compression/decompression buffers
- protobuf/JSON serialization buffers
- duplicated in-memory payloads

#### Huge `System.String` or `System.Char[]`

Often means:

- very large text payloads
- JSON/XML held in memory too long
- accidental string duplication
- giant logs accumulated in memory
- templating or concatenation issues

#### Huge `System.Object[]` or collection overhead

Often means:

- too many collections
- over-caching
- large graphs materialized from the database
- queue/backlog growth

---

## Focus on the Large Object Heap (LOH)

In .NET, objects of roughly **85,000 bytes and above** usually go to the **Large Object Heap**.

Run:

```text
!dumpheap -min 85000
```

This shows individual large objects.

### Why this matters

Huge allocation problems are often LOH problems because:

- very large arrays go to LOH
- LOH fragmentation can cause allocation failures
- buffers and payloads commonly exceed this threshold

### Then summarize only LOH-sized objects

```text
!dumpheap -stat -min 85000
```

### What to look for

- many very large `byte[]`
- many very large `string`
- one or a few giant arrays
- repeated large buffers of nearly identical size

### Interpretation examples

#### Many equally sized large `byte[]`

Often indicates:

- buffering pipeline
- pool misuse
- messages retained in queues
- repeated binary payload duplication

#### A few massive arrays

Often indicates:

- a single data structure exploded in size
- huge in-memory cache
- accidental read-all-at-once behavior
- large result set materialized all at once

---

## When LOH Is NOT the Problem: Small Object Heap Saturation

Not all huge managed heap problems involve the Large Object Heap.

A very common pattern is **millions of small objects of the same type** accumulating on the Small Object Heap (SOH). Individually each object is tiny (24–128 bytes), but multiplied across millions of instances the total dominates the heap.

### How to identify this pattern

Look at `!dumpheap -stat` sorted output. Focus on the top entries **by total bytes**, not by count alone.

Ask:

- Is one type responsible for 50%+ of the heap?
- Does that type have an unusually high **instance count** (hundreds of thousands to millions)?
- Is the individual object small (under 1 KB)?

If yes, you have a **small-object saturation** problem, not a LOH problem.

### Example signal from `!dumpheap -stat`

```text
MT          Count    TotalSize  Class Name
7ffcab12345  13,683,642  875,753,088  MyApp.TimeSeries.TimedEntry<System.Double>
7ffcab23456      90,838  185,413,760  MyApp.Domain.ITimedEntry<System.Double>[]
7ffcab34567      44,500   91,728,720  System.DateTime[]
```

Here the dominant type has **13.7 million instances at 64 bytes each** — no single object is large, but together they consume 875 MB.

### Why this happens: multiplicative explosion

The typical cause is a **fanout of instances** where each unit of business logic gets its own set of objects.

Common patterns:

- One object per (symbol × timeframe × indicator) combination
- One object per (request × pipeline stage)
- One object per (subscription × event type)

The multiplication grows rapidly: 100 symbols × 10 intervals × 50 indicators = 50,000 time series, each holding N data points.

### Investigation steps for small-object saturation

1. Note the dominant type from `!dumpheap -stat`
2. Note its MethodTable (MT) address
3. Run `!dumpheap -mt <MT>` to get object addresses
4. Inspect one with `!do <addr>` to understand its fields
5. Follow field references with `!do` to understand the containing structure (the parent object that holds many of these)
6. Run `!gcroot <addr>` on one instance to find what is keeping it alive
7. Count: how many instances are there, and how many data points per container?
8. Look at thread stacks to identify the active code path creating or retaining them

### Key question

> How many containers exist, and how many items does each hold?

Containers × items-per-container × bytes-per-item = total

If the product is your heap size, you found the source.

---



From `!dumpheap -min 85000`, pick one suspicious object address and inspect it.

### Dump object

```text
!do <objectAddress>
```

Examples:

```text
!do 000001f8a1234568
```

### For arrays

You may see:

- array type
- element count
- total size

### What to learn from `!do`

- exact type
- size
- contained fields or metadata
- whether the object is an array, string, custom type, or collection wrapper

### Reading a collection's actual item count

When inspecting a collection object (`List<T>`, `SortedList<K,V>`, `Dictionary<K,V>`, etc.), look for the `_size` or `_count` field. This is the **actual item count**. The backing array field (usually `_items`, `keys`, `values`, etc.) will have a larger capacity that is a power of two.

```text
!do <collectionAddress>
```

Look for:

```text
_size    123   <- actual items stored
_items   -> [256-element array]  <- capacity allocated
```

This distinction matters because a collection may have allocated a large backing array but only contain a fraction of its capacity.

### Reading embedded value type (struct) fields

When `!do` shows a field with `VT 1` (value type), the value column is the **memory address of the embedded struct**, not a heap object pointer. You cannot run `!do` on that address because it is not a GC-tracked heap object.

Instead, read the raw memory:

```text
dd <addressFromDoOutput> L4
```

Or for 8-byte reads:

```text
dq <addressFromDoOutput> L2
```

This is especially useful for:

- `Nullable<T>` — first DWORD is `hasValue` (1=has value), second DWORD is the value itself
- `DateTime` — stored as a 64-bit tick count
- `TimeSpan` — stored as a 64-bit tick count
- `Guid` — 16 bytes
- Any custom struct fields

Example: reading a `Nullable<Int32>` at address `000001b2_1d16ee5c`:

```text
dd 000001b21d16ee5c L2
```

Output:

```text
000001b2`1d16ee5c  00000001 0000c350
                   ^hasValue ^value (0xC350 = 50000)
```

### Repeat for several top offenders

Do not inspect only one object. Sample a few of the largest objects to see whether the pattern is:

- one giant culprit
- one type repeated thousands of times
- several different high-memory categories

---

## Find What Is Rooting the Large Objects

This is the key step for leak/retention analysis.

Use:

```text
!gcroot <objectAddress>
```

Example:

```text
!gcroot 000001f8a1234568
```

### What `!gcroot` tells you

It shows why an object is still alive by tracing it back to a GC root, such as:

- a static field
- a thread local
- a stack variable
- a handle
- a finalizer-related reference
- another retained object graph

### Most valuable root patterns

#### Static field root

Common meaning:

- global cache
- singleton retaining data forever
- event subscription chain
- accidental static collection growth

#### Stack root — thread pool task closure

Common meaning:

- an async task or `Task.Run` lambda is capturing objects in a closure
- the closure keeps the objects alive as long as the task runs
- if many tasks are queued or in flight, all their captured objects stay live simultaneously
- look for `<>c__DisplayClass` types in the root chain — these are compiler-generated closure classes

#### Stack root — synchronous call

Common meaning:

- operation still in progress
- request currently processing
- huge temporary object created on a live thread
- synchronous pipeline holding big data too long

#### Handle root / pinned handle

Common meaning:

- interop or native API pinning memory
- socket or I/O subsystem involvement
- GC fragmentation pressure
- memory pool misuse

### Do this for multiple representative objects

Run `!gcroot` on:

- one or two largest objects
- a few objects of the most expensive type
- one object from each suspicious category

If they all root to the same place, you likely found the real cause.

---

## Check for Fragmentation

A large allocation can fail not because total memory is low, but because there is no sufficiently large contiguous free block where the runtime needs it.

Run:

```text
!dumpheap -type Free -stat
!eeheap -gc
```

### Why `Free` matters

A high amount of `Free` objects inside the managed heap can indicate fragmentation.

### Typical clues

- large amount of `Free` on the LOH
- many segments
- allocation failure even though total free memory exists
- pinned buffers nearby preventing compaction effectiveness

### Interpretation

If you see a lot of LOH activity plus many large dead spaces, the issue may be:

- LOH fragmentation
- bursty large allocations
- pooling strategy that pins or retains mismatched sizes

---

## Check Pinned Handles and Interop Pressure

Run:

```text
!gchandles
!handle 0 0
```

### What to look for

- many pinned handles
- unusual handle growth
- interop-heavy code retaining buffers

Pinned objects can make fragmentation worse, especially when large buffers remain pinned.

If `!gchandles` shows many pinned handles and your large objects are arrays, investigate:

- native interop
- file I/O
- networking
- custom marshaling
- image/native library bridges

---

## Inspect Finalizer Queue

Run:

```text
!finalizequeue
```

### Why this matters

If many large objects are waiting behind finalization-related patterns, memory can remain live longer than expected.

This can indicate:

- undisposed objects
- finalizable wrappers around large buffers
- native resource wrappers delaying reclamation

---

## Check Thread Activity and Managed Stacks

Run:

```text
!threads
~*e !clrstack
~* kb
```

### Goal

You are trying to find the thread that was:

- performing the huge allocation
- building a huge list/dictionary/object graph
- buffering data
- deserializing a very large payload
- reading an entire file/stream into memory
- expanding a cache

### Stack patterns that often explain huge allocations

Look for frames related to:

- `System.Text.Json`
- `Newtonsoft.Json`
- `Encoding.GetString`
- `StringBuilder`
- `List<T>.Add`
- `Dictionary<TKey,TValue>.Resize`
- `ToArray`
- `ToList`
- ORM materialization
- `MemoryStream`
- `BinaryReader`
- image libraries
- compression libraries
- custom caching code

### Very useful combined approach

1. identify top memory-consuming type with `!dumpheap -stat`
2. root a representative object with `!gcroot`
3. inspect stacks with `~*e !clrstack`
4. correlate the root chain and stack frames to the business operation

---

## Use `!AnalyzeOOM` if an OOM Occurred

If the failure involved `OutOfMemoryException`, run:

```text
!analyzeoom
```

Depending on runtime/debugger/SOS combination, this can provide details about the last OOM allocation attempt.

### What it may reveal

- allocation size requested
- heap involved
- failure reason hints
- server GC heap-specific context

This can be extremely valuable when the question is not just “what is using memory?” but “what exact allocation request failed?”

---

## Find the Largest Instances of a Specific Type

Suppose `!dumpheap -stat` shows `System.Byte[]` as the main offender.

Run:

```text
!dumpheap -type System.Byte[]
```

Or for strings:

```text
!dumpheap -type System.String
```

### What to do next

- identify the largest few addresses
- inspect them with `!do`
- root them with `!gcroot`

This narrows the problem from “lots of bytes are alive” to “these exact objects are alive because this cache/queue/static/service is holding them.”

---

## Measure the Size of Retained Graphs

When you find a suspicious root object or custom cache entry, run:

```text
!objsize <objectAddress>
```

### Why this helps

An object itself may be small but can retain a very large graph beneath it.

Examples:

- a dictionary entry retaining a huge subtree
- one request context retaining giant buffers
- a cache node retaining many values

---

## Check Sync Blocks if Object Retention Looks Lock-Related

Run:

```text
!syncblk
```

This is not a first-line memory command, but it helps when retained objects are tied to:

- lock contention
- blocked pipelines
- stale work items not draining
- producer/consumer imbalance

If memory grows because work is stuck, lock-related evidence may show up here and in thread stacks.

---

## Distinguish Common Root Causes

Use the evidence you gathered to classify the problem.

### 1. True managed leak / unintended retention

Typical signs:

- `!eeheap -gc` is very large
- `!dumpheap -stat` shows one or more types dominating
- `!gcroot` points to static fields, caches, or long-lived graphs
- objects remain alive even though business operation should have completed

### 2. Legitimate but excessive buffering

Typical signs:

- many `byte[]` or `char[]`
- roots point to active requests or in-flight processing
- stacks show serialization, compression, download/upload, parsing, or file loading
- the code is doing large work all at once rather than streaming

### 3. LOH fragmentation

Typical signs:

- large allocations fail
- many large objects on LOH
- lots of `Free` in heap stats
- pinned buffers or churn patterns present

### 4. Native memory issue, not managed memory

Typical signs:

- process memory is huge in `!address -summary`
- managed heap is much smaller in `!eeheap -gc`
- stacks or modules indicate native libraries, memory-mapped files, image codecs, compression engines, or interop-heavy subsystems

### 5. Queue/backlog growth

Typical signs:

- lots of similar domain objects or buffers
- roots point to queue, channel, cache, or dispatcher structures
- stacks show consumers blocked or lagging

### 6. Large result materialization / over-fetching

Typical signs:

- huge `List<T>`, arrays, strings, DataTables, JSON objects
- roots point to request processing stacks
- stacks show ORM/data access or serialization layers

### 7. Multiplicative object explosion (small-object saturation)

Typical signs:

- `!dumpheap -stat` shows one domain type with millions of instances
- each individual object is small (under 1 KB)
- type is a leaf data node: time series entry, event record, measurement, tick
- parent containers (series, queues, collections) exist in large numbers
- count × avg-size matches total heap consumption
- LOH is nearly empty despite the huge heap
- roots point to active processing loops or task closures

Fix direction:

- reduce the number of parallel containers (series/queues/contexts)
- reduce the history or window retained per container
- use value types (structs) instead of classes for the leaf data node
- stream or batch instead of accumulating all history in memory

### 8. Per-instance infrastructure proliferation

Typical signs:

- `!dumpheap -stat` shows thousands to tens of thousands of infrastructure objects (`MemoryCache`, `ILogger`, `ConcurrentDictionary`, `EventHandlerList`, etc.)
- the count matches or tracks with a business object count (one cache per series, one logger per component)
- the overhead per-instance is low but the aggregate is significant
- each instance brings several satellite objects (dictionaries, arrays, internal state)

Fix direction:

- use a shared/singleton instance of the infrastructure object
- inject the shared dependency rather than constructing per business object
- review whether per-instance isolation is actually needed

---

## Recommended Command Sequence for Huge Allocation Investigation

Use this exact sequence as a repeatable checklist.

```text
.symfix
.sympath+ C:\MySymbols
.reload /f
lm
.ecxr
.exr -1
!analyze -v
.loadby sos clr
.loadby sos coreclr
!threads
!address -summary
!eeheap -gc
!dumpheap -stat
!dumpheap -stat -min 85000
!dumpheap -min 85000
!dumpheap -mt <dominantMT>
!do <objectAddress>
dd <valueTypeFieldAddress> L4
!gcroot <objectAddress>
!dumpheap -type Free -stat
~*e !clrstack
~* kb
!finalizequeue
!gchandles
!analyzeoom
```

### Important notes

Do **not** expect both `.loadby sos clr` and `.loadby sos coreclr` to succeed. Use the one appropriate for the runtime in the dump.

Replace `<dominantMT>` with the MethodTable address from `!dumpheap -stat` for the most expensive type.

Use `dd <address> L4` to read raw memory when `!do` fails on an embedded value type field.

---

## Practical Workflow Example

Assume:

- process used 14 GB
- dump opens successfully
- `!eeheap -gc` shows 10+ GB managed heap
- `!dumpheap -stat` shows `System.Byte[]` dominating
- `!dumpheap -stat -min 85000` shows thousands of large byte arrays

### Next moves

1. run `!dumpheap -type System.Byte[]`
2. inspect the largest few with `!do <addr>`
3. run `!gcroot <addr>` on several of them
4. look for repeated root pattern
5. inspect related stacks with `~*e !clrstack`

### Example conclusion patterns

#### Rooted by static cache dictionary

Likely issue:

- unbounded cache
- missing eviction
- too-large cached payloads

#### Rooted by active request stacks

Likely issue:

- request buffering entire payloads in memory
- no streaming
- multiple copies of same payload in pipeline

#### Rooted by pinned handles

Likely issue:

- native interop or I/O pinning large buffers
- fragmentation risk

---

## Practical Workflow Example: Small-Object Saturation

Assume:

- process used 1.3 GB
- `!eeheap -gc` shows 1.3 GB managed heap
- `!dumpheap -stat -min 85000` shows only a handful of LOH objects (trivial)
- `!dumpheap -stat` (sorted by total bytes) shows a single domain type with millions of instances

Example stat output (trimmed):

```text
MT             Count    TotalSize  Class Name
7ffcab12345  13,683,642  875,753,088  MyApp.Realtime.TimedEntry<Double>
7ffcab23456      90,838  185,413,760  MyApp.Domain.ITimedEntry<Double>[]
7ffcab34567      44,500   91,728,720  System.DateTime[]
```

### Next moves

1. Note the dominant type MT: `7ffcab12345`
2. Run `!dumpheap -mt 7ffcab12345` to get object addresses
3. Inspect a representative instance: `!do <addr>`
4. The fields will reveal a small data carrier (e.g., Timestamp + Value)
5. Follow the field references upward: `!do <parentFieldAddr>` to find the container
6. Inspect the container to see: how many items does it hold? (`_size` field)
7. Run `!gcroot <addr>` on the container to find the root
8. If `_size` is 237 and there are 44,141 containers: 44,141 × 237 × item-size ≈ total heap
9. Inspect any config/limit field on the container (use `dd <valueTypeAddr> L4` if it is a struct/Nullable)
10. Run `~*e !clrstack` to find the active code paths that created or fill the containers

### Example conclusion patterns

#### Many containers × many items, rooted by task closures

Likely issue:

- a data processing pipeline creates one container per symbol/interval/indicator combination
- all containers are simultaneously live because the tasks are in flight
- each container accumulates history without a tight bound

#### Container limit configured too large

Likely issue:

- a `_limit` or `MaxCapacity` field exists but is set to an impractically large value (e.g., 50,000 when only 300 are needed)
- during a full replay, memory grows toward `limit × containers × item-size`

#### Infrastructure objects co-located with business objects

Likely issue:

- each business object creates its own `MemoryCache`, `ILogger`, or similar
- count of infrastructure objects matches count of business objects
- fix: share the infrastructure object across all business objects

---

## If the Dump Is Too Small

If commands fail because the dump lacks heap content, you can still do useful work.

### Run these anyway

```text
.ecxr
.exr -1
!analyze -v
!threads
~*e !clrstack
!address -summary
lm
```

### What you can still learn

- exception type
- failing thread
- stack at failure
- whether memory pressure was likely involved
- whether the application was allocating huge structures or reading large payloads at the time
- whether native modules were involved

### What to ask for next time

Request a better dump type, preferably:

- dump with heap
- full user-mode dump
- a dump captured when memory is already high, not after process teardown has progressed

---

## Common Pitfalls

### 1. Wrong dump architecture

Symptoms:

- SOS load fails
- commands produce nonsense
- heap commands do not work

Fix:

- use x64 CDB for x64 dump, x86 CDB for x86 dump

### 2. Symbols not loaded

Symptoms:

- unclear stacks
- module names only
- poor `!analyze -v` results

Fix:

```text
.symfix
.sympath+ <private pdb path>
.reload /f
```

### 3. App binaries unavailable

Symptoms:

- missing module resolution
- poor managed/native frame clarity

Fix:

- use `-i` image path when opening the dump

### 4. Mismatched runtime files / DAC problems

Symptoms:

- SOS commands fail even though runtime module is visible

Fix:

- use latest debugger tools
- verify runtime match
- manually load matching SOS if needed

### 5. Assuming all high memory is managed

Symptoms:

- managed commands do not explain total working set

Fix:

- compare `!address -summary` with `!eeheap -gc`

### 6. Looking only at type totals but not roots

Symptoms:

- you know what is large but not why it survives

Fix:

- always follow `!dumpheap` with `!gcroot`

---

## Very Useful “What Does This Usually Mean?” Table

### `System.Byte[]` dominates

Usually means:

- buffering
- binary payload retention
- streams read fully into memory
- compression/image/network payload duplication

### `System.String` dominates

Usually means:

- large text payloads
- JSON/XML retained
- giant logs or string concatenation
- duplicated request/response content

### `System.Object[]` dominates

Usually means:

- collection growth
- object graph expansion
- large list/dictionary backing arrays

### `Free` is high on heap stats

Usually means:

- fragmentation
- churn
- allocation/free patterns leaving gaps

### `!gcroot` ends at static field

Usually means:

- cache/singleton/global state retention

### `!gcroot` ends at stack

Usually means:

- request still active
- temporary data still in scope

### `!gcroot` ends at pinned handle

Usually means:

- interop/I/O pinning and possible fragmentation pressure

### One domain type dominates with millions of instances

Usually means:

- multiplicative object explosion (many containers × many items)
- each leaf data record is a separately heap-allocated class object
- a fanout of (symbol × timeframe × indicator) or similar dimensions
- check: containers × items × item-size ≈ heap total

### Many infrastructure objects (MemoryCache, Logger, ConcurrentDictionary) in counts matching domain objects

Usually means:

- per-instance infrastructure creation instead of a shared instance
- each business object constructed its own cache/logger/event bus
- fix: inject shared singleton infrastructure

### `!dumpheap -stat -min 85000` shows almost nothing despite a huge heap

Usually means:

- the problem is on the SOH, not the LOH
- look at the full `!dumpheap -stat` for the dominant small-object type
- do NOT skip past the LOH check — confirming LOH is small is a useful signal

---

## Suggested Notes Template While Analyzing a Dump

Use this template as you work.

```text
Dump file:
Process architecture:
Runtime family (.NET Framework / .NET / .NET Core):
Exception:
Managed heap total:
Native/private memory summary:
Top managed types by size:
Top LOH types:
LOH assessment (large or trivial?):
Dominant small-object type (if SOH saturation):
Dominant type instance count:
Dominant type avg size (bytes):
Container type (holds dominant objects):
Container count:
Items per container (avg):
containers × items × item-size =:
Representative large object addresses:
Representative gcroot chains:
Root type (static / stack-closure / handle):
Infrastructure object count vs domain object count:
Relevant thread IDs:
Relevant managed stacks:
Fragmentation evidence:
Pinned handle evidence:
Finalizer backlog evidence:
Likely root cause:
Recommended code fix:
```

---

## Minimal Copy-Paste Session for First Pass

### For .NET Framework

```text
.symfix
.sympath+ C:\MySymbols
.reload /f
lm
.ecxr
.exr -1
!analyze -v
.loadby sos clr
!threads
!address -summary
!eeheap -gc
!dumpheap -stat
!dumpheap -stat -min 85000
!dumpheap -min 85000
!dumpheap -type Free -stat
~*e !clrstack
!gchandles
!finalizequeue
!analyzeoom
```

### For .NET / .NET Core / .NET 5+

```text
.symfix
.sympath+ C:\MySymbols
.reload /f
lm
.ecxr
.exr -1
!analyze -v
.loadby sos coreclr
!threads
!address -summary
!eeheap -gc
!dumpheap -stat
!dumpheap -stat -min 85000
!dumpheap -min 85000
!dumpheap -type Free -stat
~*e !clrstack
!gchandles
!finalizequeue
!analyzeoom
```

---

## Running Multiple Commands Without Re-Opening the Dump

Opening a large dump file (especially 1+ GB) takes several seconds each time. To avoid re-opening it for every command batch, write your commands to a text file and pass it to CDB with the `-cf` flag.

### Create a command script

Create a plain text file, for example `C:\Temp\analyze.cdb`:

```text
.symfix
.reload /f
.loadby sos coreclr
!dumpheap -stat
!dumpheap -stat -min 85000
!eeheap -gc
~*e !clrstack
q
```

### Run CDB with the script

```bat
cdb.exe -z C:\Dumps\AppCrash.dmp -nosqm -cf C:\Temp\analyze.cdb
```

### Why this is useful

- you can iterate on the command list without retyping in CDB prompt
- the output can be redirected or piped for further processing
- repeatable: run the exact same set of commands against multiple dumps
- faster than interactive session for batch diagnostics

### Capture output to a file

```bat
cdb.exe -z C:\Dumps\AppCrash.dmp -nosqm -cf C:\Temp\analyze.cdb > C:\Temp\output.txt 2>&1
```

Then grep or search the output file for the fields you care about.

---

## How to Exit CDB

When done:

```text
q
```

---

## Final Decision Checklist

Before you conclude, make sure you can answer these clearly:

- Is the dominant memory usage managed or native?
- Which exact managed types consume the most bytes?
- Are large allocations mostly on the LOH, or is the problem millions of small SOH objects?
- If LOH is small, did you identify the dominant small-object type and its container?
- What is the containers × items × item-size calculation? Does it match the heap total?
- Are suspicious objects rooted by stack (task closures), static fields, handles, or finalizers?
- Is there fragmentation evidence?
- Is there pinning evidence?
- Are there unexpectedly many infrastructure objects (caches, loggers) tracking domain object count?
- Which code path or business operation correlates with the large allocations?
- Is the issue a leak, backlog, over-buffering, over-materialization, multiplicative explosion, or native memory growth?

If you can answer those, you usually have enough evidence to produce a code-level fix plan.

---

## Bottom Line

For huge memory allocation issues in .NET dumps, the most productive sequence is usually:

1. **Open dump correctly** with symbols and proper architecture
2. **Load SOS**
3. **Compare native vs managed memory** using `!address -summary` and `!eeheap -gc`
4. **Find top types** with `!dumpheap -stat` — sort by total bytes, not count
5. **Check whether LOH is the source** with `!dumpheap -stat -min 85000`; if LOH is small, the problem is SOH saturation
6. **For LOH problems**: inspect large objects with `!do`, root them with `!gcroot`
7. **For SOH saturation**: identify the dominant type's MT, get object addresses with `!dumpheap -mt <MT>`, inspect the container structure, compute containers × items × item-size
8. **Read embedded struct fields** with `dd <addr> L4` when `!do` fails on value-type fields
9. **Find retention paths** with `!gcroot` — note whether roots are static fields, task closures, or handles
10. **Correlate with thread stacks** using `~*e !clrstack`
11. **Check for infrastructure proliferation**: if many infrastructure objects match domain object count, that is a shared-instance problem
12. **Check fragmentation and pinning**
13. **Classify the root cause** and propose the code fix

That sequence will solve the majority of .NET dump investigations involving giant allocations, memory explosions, and managed heap retention.
