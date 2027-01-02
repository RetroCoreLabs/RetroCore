# Filtering the bus monitor

The Bus Activity window (**View > Bus Activity…**) shows what goes over the buses of the running
machine. A bus is busy: one LOAD that fails and one directory on a Commodore 64 make 3,438 records,
and 3,334 of them are line changes. The filter lets you say what you want to see and what you do not.

![The filter on a Commodore 64: all records, the Add menu, only the bytes, the right-click menu, hiding with a minus sign, a saved filter, a word the bus does not have, the story without what went well, and the memory](images/bus-filter/bus-filter.gif)

The same filter works in four places:

| Where | What it does |
|---|---|
| The **Records** list of a bus page | Shows only the records that fit |
| The **Story** list of a bus page | Shows only the pieces of work (LOAD, SAVE, disk read) that fit |
| The commands `bus.dump`, `bus.read`, `bus.follow`, `bus.transfers` and their MCP tools | Give only what fits |
| The command `bus.filter`, and **Record only this** in the window | Records only what fits; the rest is never stored |

Showing through a filter changes nothing in what was recorded. Take the filter away and everything is there again.

## How a filter is written

A filter is one line of terms with spaces between them. Every term must fit.

```text
kind:bytes                 only records of the kind "bytes"
kind:bytes dir:in          bytes, and only those that come from a device
kind:bytes,fastload        bytes or fast loads: values with commas, any of them may fit
-kind:lines                a minus sign hides: everything but the line changes
port:3F8-3FF               a range of numbers
device:8 -command:unlisten device 8, but not its UNLISTEN bytes
text:"READ ERROR"          records whose words hold this text, capital letters or not
```

A record that has no such thing is not shown by a term that picks and not hidden by a term that
hides. An interrupt has no port: `port:60` does not show it, `-port:60` leaves it in the list.

A word the bus does not have is refused, and the answer names the words it has:

![A filter with a word the bus does not have: the row says which words there are, and every record stays](images/bus-filter/refused.png)

## In the window

### The Records list

Open a bus page, press **Record**, and choose **Records**. Without a filter every record is listed:

![The records of the serial bus of a Commodore 64 without a filter: line changes, one after the other](images/bus-filter/records-all.png)

Type a filter in the row above the list and press Enter, or click it together:

- **Add** lists every word of this bus with its values, once under **Show only** and once under **Hide**.

  ![The Add menu of the filter row, with Show only and Hide](images/bus-filter/add-menu.png)

- **Right-click a record** to show only, or hide, what that record holds.

  ![The menu of a record: Show only and Hide for its kind, direction, command and value](images/bus-filter/right-click.png)

- **Show all** takes the filter away.
- **Record only this** makes the filter the one the bus records with, so its store is not filled with the rest.

With `kind:bytes` only the bytes that went over the cable are left:

![The same records through the filter kind:bytes: 104 bytes of 3,438 records](images/bus-filter/records-bytes.png)

A minus sign hides. `-kind:lines -command:listen,unlisten` takes away the line changes and two commands:

![The records without line changes and without LISTEN and UNLISTEN](images/bus-filter/records-hide.png)

### Saved filters

**Saved** keeps a filter under a name and lists the ones you have. A filter is saved for a kind of
bus: one saved on the serial bus of a Commodore 64 is there on a Commodore 128 too.

![The Saved menu with one saved filter, "Save this filter as" and "Delete a saved filter"](images/bus-filter/saved-menu.png)

### The Story list

The story tells each piece of work as one line. Press **Filter** above the story to get its filter
row. The words are the same on every bus:

| Word | Means | Example |
|---|---|---|
| `device:` | The device the work is with (also `who:`, `drive:`, `target:`) | `device:8` |
| `channel:` | The channel on the device, on a bus that has channels | `channel:15` |
| `result:` | How it ended: `ok`, `failed`, `note`, `going` | `-result:ok` |
| `bytes:` | How many bytes of data went over | `bytes:1000-99999` |
| `block:` | The first block, for work that is about blocks | `block:0-63` |
| `text:` | Words in what it is, how it went, its result or its cause | `text:"not found"` |

`-result:ok` hides everything that went well. What is left is what to look at:

![The story through the filter -result:ok: only the LOAD that failed is left](images/bus-filter/story-problems.png)

### The memory

The page of the memory lists its records under the picture, with the same filter row.
`kind:write addr:A0-A2` answers "who writes to these three bytes, and what":

![The memory page: the picture of the memory and, under it, only the writes to the bytes A0 to A2](images/bus-filter/memory.png)

Recording every access of the memory slows the machine down. **Record only this** keeps the store for what you look for.

### All buses

The page **All buses** puts every bus and the processor trace in one list. A filter there picks
from every bus that knows its words. A filter that only hides (every term has a minus sign) leaves
the other buses as they are.

## The words of each bus

`bus.fields <bus>` prints this list for the machine that runs, with the filter in use and the saved filters.

### IEC, the Commodore serial bus

| Word | Values |
|---|---|
| `kind:` | `lines` (a line changes), `bytes` (a command or data byte), `fastload` (a load or save that skipped the bus), `notes` (what is said about the traffic) |
| `line:` | `atn`, `clk`, `data`, `srq`, `reset` |
| `device:` (`who:`) | 0 to 30 |
| `dir:` | `in` (from a device), `out` (from the computer) |
| `command:` | `listen`, `unlisten`, `talk`, `untalk`, `secondary`, `close`, `open` |
| `value:` (`byte:`) | the byte, hex 00 to FF |

### ISA, the PC expansion bus

| Word | Values |
|---|---|
| `kind:` | `in` (a port is read), `out` (a port is written), `io` (either), `irq`, `dma` |
| `port:` | the I/O port, hex |
| `card:` (`slot:`, `who:`) | the slot of the card |
| `irq:` | the interrupt line, 0 to 15 |
| `dma:` | the DMA channel, 0 to 7 |
| `value:` | the byte read or written, hex |

### ATA (IDE) disks

| Word | Values |
|---|---|
| `kind:` | `read`, `write` (a register), `command`, `data` (a word through the data port) |
| `reg:` | `data`, `error`, `count`, `lba-low`, `lba-mid`, `lba-high`, `drive-head`, `status`, `control` |
| `drive:` | `master`, `slave` |
| `dir:` | `in` (from the drive), `out` (to the drive) |
| `value:` | the byte or word, hex |

### SCSI

| Word | Values |
|---|---|
| `kind:` | `control` (a signal edge), `data` (a byte handed over), `command` (a whole command block) |
| `phase:` | `data-out`, `data-in`, `command`, `status`, `msg-out`, `msg-in` |
| `target:` (`who:`, `device:`) | the SCSI id, 0 to 7; a signal edge does not carry it |
| `value:` | the byte handed over, hex |

### Econet

| Word | Values |
|---|---|
| `kind:` | `scout`, `data`, `ack` |
| `from:` | the station that sends, 0 to 255 |
| `to:` | the station the frame is for; 255 is every station |
| `station:` (`who:`) | the sender or the receiver |
| `port:` | the port of a scout, hex; the other frames do not carry it |

### The memory

| Word | Values |
|---|---|
| `kind:` | `read`, `write`, `fetch` (an instruction is read), `in`, `out`, `io` (ports), `dma` (a chip moves data by itself), `mem` (read, write or fetch) |
| `addr:` (`address:`) | the address or port number, hex |
| `value:` (`data:`) | the value read or written, hex |
| `space:` | the number of the address space, on a machine that has several |
| `by:` (`who:`) | who made the access: 0 is the processor, another number a chip |

## From the command window

```text
bus.trace on iec                          start recording
bus.dump iec 50 --show="kind:bytes"       the last 50 records that are bytes
bus.read iec --after 1200 --show="-kind:lines"
bus.follow iec --show="kind:bytes dir:in" wait for the next ones that fit
bus.transfers iec --show="-result:ok"     the work that did not go well
bus.filter iec kind:bytes,fastload        record only this from now on
bus.filter iec                            record everything again
bus.fields iec                            the words of this bus, the filter in use, the saved filters
bus.filter.save iec no-lines -kind:lines  save a filter under a name
bus.filter.load iec no-lines              record with a saved filter
bus.dump iec --show=@no-lines             look through a saved filter
bus.filter.list                           the saved filters
bus.filter.delete iec no-lines            take one away
```

`bus.wait` and `bus.stop` take the same words for the event to wait for or to stop the machine on:
`bus.stop isa kind:irq -irq:0` stops at every interrupt but the timer's.

In the window program, `ui.bus.filter kind:bytes -dir:out` sets the filter of the Records list of
the page in front, `ui.bus.filter --story -result:ok` that of the story, and `ui.state` tells the
filter in use.

## Through MCP

Every command above has an MCP tool; [Controlling RetroCore through MCP](MCP.md) lists them.
`show` is the argument that filters what a tool gives:

```text
bus_trace_on       {"bus": "iec"}
bus_filter_fields  {"bus": "iec", "json": true}
bus_trace_dump     {"bus": "iec", "count": 50, "show": "kind:bytes"}
bus_transfers      {"bus": "iec", "show": "-result:ok", "json": true}
bus_follow         {"bus": "iec", "show": "kind:bytes", "json": true}
bus_follow         {"bus": "iec", "show": "kind:bytes", "json": true, "after": 1234}
```

`bus_follow` is how a client reads a bus as a stream: when nothing new fits, it waits until
something does, and each answer holds `after`, the number to give in the next call.
