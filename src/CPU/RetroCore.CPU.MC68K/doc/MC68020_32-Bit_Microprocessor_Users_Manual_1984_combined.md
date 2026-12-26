## Page 1

# MC68020

## 32-Bit Microprocessor User's Manual

#### MC68020UM/ADI

---

## MOTOROLA

---

### The 32-Bit Performance Standard

---

## Page 2

# MC68020

## 32-BIT MICROPROCESSOR

### USER'S MANUAL

---

## Page 3

I'm unable to convert the content of the document as it appears to be completely blank. If you have another document or need assistance with something else, please let me know!

---

## Page 4

# MC68020

## 32-BIT MICROPROCESSOR USER’S MANUAL

PRATICE-HALL, Inc., Englewood Cliffs, N.J. 07632

---

## Page 5

# Motorola Documentation

ISBN 0-13-544418-0  
ISBN 0-13-544467-9 (Limited ed.)

**Editorial/production supervision:** Barbara A. Cassel  
**Manufacturing buyer:** Gordon Osbourne

© 1984 by Motorola Inc.

All rights reserved. No part of this book may be reproduced in any form or by any means without permission in writing from the publisher.

---

This document contains information on a new product. Specifications and information herein are subject to change without notice. Motorola reserves the right to make changes to any products herein to improve functioning or design. Although the information in this document has been carefully reviewed and is believed to be reliable, Motorola does not assume any liability arising out of the application or use of any product or circuit described herein; neither does it convey any license under its patent rights nor the rights of others.

Motorola, Inc. general policy does not recommend the use of its components in life support applications where a failure or malfunction of the component may directly threaten life or injury. Per Motorola Terms and Conditions of Sale, the user of Motorola components in life support applications assumes all risk of such use and indemnifies Motorola against all damages.

**Printed in the United States of America**

| | | | | | | | | | |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |

ISBN 0-13-544418-0  
ISBN 0-13-544467-9 (LIMITED ED.:) 01

**Prentice-Hall International Inc.,** London  
**Prentice-Hall of Australia Pty. Limited,** Sydney  
**Prentice-Hall do Brasil, Ltda.,** Rio de Janeiro  
**Prentice-Hall Canada Inc.,** Toronto  
**Prentice-Hall of India Private Limited,** New Delhi  
**Prentice-Hall of Japan, Inc.,** Tokyo  
**Prentice-Hall of Southeast Asia Pte. Ltd.,** Singapore  
**Whitehall Books Limited,** Wellington, New Zealand

---

## Page 6

# TABLE OF CONTENTS

| Paragraph Number | Title | Page Number |
| ---------------- | ----- | ----------- |
| **Section 1** | **Introduction** | |
| 1.1 | Data Types and Addressing Modes | 1-4 |
| 1.2 | Instruction Set Overview | 1-5 |
| 1.3 | Virtual Memory/Machine Concepts | 1-7 |
| 1.3.1 | Virtual Memory | 1-7 |
| 1.3.2 | Virtual Machine | 1-7 |
| 1.4 | Pipelined Architecture | 1-8 |
| **Section 2** | **Data Organization and Addressing Capabilities** | |
| 2.1 | Operand Size | 2-1 |
| 2.2 | Data Organization in Registers | 2-1 |
| 2.2.1 | Data Registers | 2-1 |
| 2.2.2 | Address Registers | 2-2 |
| 2.2.3 | Control Registers | 2-2 |
| 2.3 | Data Organization in Memory | 2-2 |
| 2.4 | Instruction Format | 2-4 |
| 2.5 | Program/Data References | 2-5 |
| 2.6 | Addressing | 2-5 |
| 2.7 | Registers: Notation Conventions | 2-5 |
| 2.8 | Effective Address | 2-6 |
| 2.8.1 | Register Direct Modes | 2-6 |
| 2.8.1.1 | Data Register Direct | 2-6 |
| 2.8.1.2 | Address Register Direct | 2-7 |
| 2.8.2 | Register Indirect Modes | 2-7 |
| 2.8.2.1 | Address Register Indirect | 2-7 |
| 2.8.2.2 | Address Register Indirect with Postincrement | 2-7 |
| 2.8.2.3 | Address Register Indirect with Predecrement | 2-8 |
| 2.8.2.4 | Address Register Indirect with Displacement | 2-8 |
| 2.8.3 | Register Indirect with Index Modes | 2-8 |
| 2.8.3.1 | Address Register Indirect with Index (8-Bit Displacement) | 2-9 |
| 2.8.3.2 | Address Register Indirect with Index (Base Displacement) | 2-9 |
| 2.8.4 | Memory Indirect | 2-10 |
| 2.8.4.1 | Memory Indirect Post-Indexed | 2-11 |
| 2.8.4.2 | Memory Indirect Pre-Indexed | 2-12 |
| 2.8.5 | Program Counter Indirect with Displacement Mode | 2-13 |
| 2.8.6 | Program Counter Indirect with Index Modes | 2-13 |
| 2.8.6.1 | PC Indirect with Index (8-Bit Displacement) | 2-14 |

---

## Page 7

# TABLE OF CONTENTS (Continued)

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 2.8.6.2 | PC Indirect with Index (Base Displacement) | 2-14 |
| 2.8.7 | Program Counter Memory Indirect Modes | 2-15 |
| 2.8.7.1 | Program Counter Memory Indirect Post-Indexed | 2-16 |
| 2.8.7.2 | Program Counter Memory Indirect Pre-Indexed | 2-17 |
| 2.8.8 | Absolute Address Modes | 2-18 |
| 2.8.8.1 | Absolute Short Address | 2-18 |
| 2.8.8.2 | Absolute Long Address | 2-18 |
| 2.8.9 | Immediate Data: | 2-19 |
| 2.9 | Effective Address Encoding Summary | 2-19 |
| 2.10 | System Stack | 2-20 |
| 2.11 | User Program Stacks | 2-21 |
| 2.12 | Queues | 2-22 |

## Section 3 Instruction Set Summary

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 3.1 | Data Movement | 3-2 |
| 3.2 | Integer Arithmetic Operations | 3-2 |
| 3.3 | Logical Operations | 3-4 |
| 3.4 | Shift and Rotate Operations | 3-4 |
| 3.5 | Bit Manipulation Operations | 3-5 |
| 3.6 | Bit Field Operations | 3-6 |
| 3.7 | Binary Coded Decimal Operations | 3-6 |
| 3.8 | Program Control Operations | 3-7 |
| 3.9 | System Control Operations | 3-8 |
| 3.10 | Multiprocessor Operations | 3-9 |

## Section 4 Signal Description

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 4.1 | Function Code Signals (FC0 through FC2) | 4-2 |
| 4.2 | Address Bus (A0 through A31) | 4-2 |
| 4.3 | Data Bus (D0 through D31) | 4-2 |
| 4.4 | Transfer Size (SIZ0, SIZ1) | 4-2 |
| 4.5 | Asynchronous Bus Control Signals | 4-2 |
| 4.5.1 | External Cycle Start (ECS) | 4-2 |
| 4.5.2 | Operand Cycle Start (OCS) | 4-3 |
| 4.5.3 | Read-Modify-Write Cycle (RMC) | 4-3 |
| 4.5.4 | Address Strobe (AS) | 4-3 |
| 4.5.5 | Data Strobe (DS) | 4-3 |
| 4.5.6 | Read/Write (R/W) | 4-3 |
| 4.5.7 | Data Buffer Enable (DBEN) | 4-3 |
| 4.5.8 | Data Transfer and Size Acknowledge (DSACK0, DSACK1) | 4-3 |
| 4.6 | Cache Disable (CDIS) | 4-4 |

---

## Page 8

# TABLE OF CONTENTS (Continued)

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 4.7 | Interrupt Control Signals | 4-4 |
| 4.7.1 | Interrupt Priority Level (IPL0, IPL1, IPL2) | 4-4 |
| 4.7.2 | Interrupt Pending (IPEND) | 4-4 |
| 4.7.3 | Autovector (AVEC) | 4-4 |
| 4.8 | Bus Arbitration Signals | 4-4 |
| 4.8.1 | Bus Request (BR) | 4-4 |
| 4.8.2 | Bus Grant (BG) | 4-4 |
| 4.8.3 | Bus Grant Acknowledge (BGACK) | 4-5 |
| 4.9 | Bus Exception Control Signals | 4-5 |
| 4.9.1 | Reset (RESET) | 4-5 |
| 4.9.2 | Halt (HALT) | 4-5 |
| 4.9.3 | Bus Error (BERR) | 4-5 |
| 4.10 | Clock (CLK) | 4-6 |
| 4.11 | Signal Summary | 4-6 |

# Section 5
## Bus Operation

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 5.1 | Operand Transfer Mechanism | 5-2 |
| 5.1.1 | Dynamic Bus Sizing | 5-2 |
| 5.1.2 | Misalignment of Bus Transfers | 5-10 |
| 5.1.3 | Effects of Dynamic Bus Sizing and Operand Misalignment | 5-14 |
| 5.1.4 | Address, Size, and Data Bus Relationships | 5-16 |
| 5.2 | Bus Operation | 5-18 |
| 5.2.1 | Read Cycles | 5-18 |
| 5.2.2 | Write Cycle | 5-22 |
| 5.2.3 | Read-Modify-Write Cycle | 5-22 |
| 5.2.4 | CPU Space Cycles | 5-26 |
| 5.2.4.1 | Interrupt Operation | 5-26 |
| 5.2.4.1.1 | Interrupt Levels | 5-26 |
| 5.2.4.1.2 | Recognition of Interrupts | 5-27 |
| 5.2.4.1.3 | Interrupt Acknowledge Sequences (IACK) | 5-27 |
| 5.2.4.1.4 | Spurious Interrupt | 5-31 |
| 5.2.4.1.5 | IACK Generation | 5-31 |
| 5.2.4.2 | Breakpoint Acknowledge Cycle | 5-31 |
| 5.2.4.3 | Coprocessor Operations | 5-34 |
| 5.2.5 | Bus Error and Halt Operation | 5-34 |
| 5.2.5.1 | Bus Error Operation | 5-34 |
| 5.2.5.2 | Retry Operation | 5-35 |
| 5.2.5.3 | Halt Operation | 5-39 |
| 5.2.5.4 | Double Bus Faults | 5-39 |
| 5.2.6 | Reset Operation | 5-41 |
| 5.2.7 | Bus Arbitration | 5-42 |

---

## Page 9

# TABLE OF CONTENTS (Continued)

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 5.2.7.1 | Requesting the Bus | 5-46 |
| 5.2.7.2 | Receiving the Bus Grant | 5-46 |
| 5.2.7.3 | Acknowledgement of Mastership | 5-46 |
| 5.2.7.4 | Bus Arbitration Control | 5-47 |
| 5.2.8 | The Relationship of DSACK, BERR, and HALT | 5-49 |
| 5.2.9 | Asynchronous versus Synchronous Operation | 5-50 |
| 5.2.9.1 | Asynchronous Operation | 5-50 |
| 5.2.9.2 | Synchronous Operation | 5-51 |

# Section 6
## Processing States

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 6.1 | Privilege States | 6-1 |
| 6.1.1 | Use of Privilege States | 6-2 |
| 6.1.2 | Supervisor States | 6-2 |
| 6.1.3 | User State | 6-3 |
| 6.1.4 | Change of Privilege State | 6-3 |
| 6.1.5 | Address Space Types | 6-4 |
| 6.1.6 | CPU Space | 6-4 |
| 6.2 | Exception Processing | 6-4 |
| 6.2.1 | Exception Vectors | 6-5 |
| 6.2.2 | Exception Stack Frame | 6-6 |
| 6.2.3 | Exception Types | 6-6 |
| 6.2.4 | Exception Processing Sequence | 6-7 |
| 6.2.5 | Multiple Exceptions | 6-7 |
| 6.3 | Exception Processing: Detail | 6-8 |
| 6.3.1 | Reset | 6-8 |
| 6.3.2 | Address Error | 6-9 |
| 6.3.3 | Bus Error | 6-9 |
| 6.3.4 | Instruction Traps | 6-10 |
| 6.3.5 | Breakpoints | 6-10 |
| 6.3.6 | Format Error | 6-11 |
| 6.3.7 | Illegal or Unimplemented Instructions | 6-11 |
| 6.3.8 | Privilege Violations | 6-12 |
| 6.3.9 | Tracing | 6-13 |
| 6.3.10 | Interrupts | 6-14 |
| 6.3.11 | Return From Exception | 6-15 |
| 6.4 | Bus Fault Recovery | 6-16 |
| 6.4.1 | Special Status Word | 6-17 |
| 6.4.2 | Completing the Bus Cycle(s) | 6-17 |
| 6.4.2.1 | Completing the Bus Cycle(s) via Software | 6-18 |
| 6.4.2.2 | Completing the Bus Cycle(s) via RTE | 6-19 |
| 6.5 | MC68020 Exception Stack Frames | 6-19 |

---

## Page 10

# TABLE OF CONTENTS (Continued)

| Paragraph Number | Title                                                  | Page Number |
|------------------|--------------------------------------------------------|-------------|
| 6.5.1            | Normal Four Word Stack Frame                           | 6-19        |
| 6.5.2            | Throwaway Four Word Stack Frame                        | 6-19        |
| 6.5.3            | Normal Six Word Stack Frame                            | 6-20        |
| 6.5.4            | Coprocessor Mid-Instruction Exception Stack Frame      | 6-20        |
| 6.5.5            | Short Bus Cycle Fault Stack Frame                      | 6-21        |
| 6.5.6            | Long Bus Cycle Fault Stack Frame                       | 6-22        |
| 6.5.7            | Stack Frame Summary                                    | 6-23        |

# Section 7  
## On-Chip Cache Memory

| Paragraph Number | Title                                                  | Page Number |
|------------------|--------------------------------------------------------|-------------|
| 7.1              | Cache Design and Operation                             | 7-1         |
| 7.1.1            | On-Chip Cache Organization                             | 7-1         |
| 7.1.2            | Cache Control                                          | 7-2         |
| 7.1.2.1          | Cache Control Register                                 | 7-2         |
| 7.1.2.2          | E — Enable Cache                                       | 7-3         |
| 7.1.2.3          | F — Freeze Cache                                       | 7-3         |
| 7.1.2.4          | CE — Clear Entry                                       | 7-3         |
| 7.1.2.5          | C — Clear Cache                                        | 7-3         |
| 7.2              | Cache Address Register                                 | 7-3         |
| 7.3              | Cache Disable Input                                    | 7-4         |
| 7.4              | Cache Initialization                                   | 7-4         |

# Section 8  
## Coprocessor Interface Description

| Paragraph Number  | Title                                                 | Page Number |
|-------------------|-------------------------------------------------------|-------------|
| 8.1               | The Coprocessor Concept                               | 8-1         |
| 8.2               | Coprocessor States                                    | 8-1         |
| 8.3               | Coprocessor Operations                                | 8-2         |
| 8.4               | Coprocessor Bus Definition                            | 8-3         |
| 8.4.1             | Use of Signals                                        | 8-3         |
| 8.4.2             | Timing                                                | 8-3         |
| 8.4.3             | Interprocessor Transfers                              | 8-4         |
| 8.4.3.1           | Processor-to-Coprocessor Transfer (Write)             | 8-4         |
| 8.4.3.2           | Coprocessor to Processor Transfer (Read)              | 8-4         |
| 8.5               | Coprocessor Interface Registers                       | 8-5         |
| 8.5.1             | Response Register ($00)                               | 8-6         |
| 8.5.2             | Control Register ($02)                                | 8-7         |
| 8.5.3             | Save Register ($04)                                   | 8-7         |
| 8.5.4             | Restore Register ($06)                                | 8-7         |
| 8.5.5             | Operation Word Register ($08)                         | 8-7         |
| 8.5.6             | Command Word Register ($0A)                           | 8-7         |
| 8.5.7             | Condition Register ($0E)                              | 8-8         |
| 8.5.8             | Operand Register ($10)                                | 8-8         |

---

## Page 11

# TABLE OF CONTENTS  
(Continued)

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 8.5.9 | Register Selector ($14) | 8-8 |
| 8.5.10 | Instruction Address Register ($18) | 8-8 |
| 8.5.11 | Operand Address Register ($1C) | 8-9 |
| 8.6 | Coprocessor Instructions | 8-9 |
| 8.6.1 | General Instruction | 8-9 |
| 8.6.2 | Conditional Instructions | 8-9 |
| 8.6.2.1 | Branch Instructions | 8-10 |
| 8.6.2.2 | Condition Type Instructions | 8-10 |
| 8.6.3 | System Control Instructions | 8-12 |
| 8.6.3.1 | Coprocessor Save Instruction | 8-12 |
| 8.6.3.2 | Coprocessor Restore Instruction | 8-12 |
| 8.7 | Primitives/Response | 8-13 |
| 8.7.1 | Response Register: Detail | 8-14 |
| 8.7.2 | Instruction Scanning | 8-15 |
| 8.8 | Primitive Set | 8-16 |
| 8.8.1 | Busy | 8-16 |
| 8.8.2 | Null (No Operands) | 8-17 |
| 8.8.3 | Transfer Operation Word | 8-17 |
| 8.8.4 | Transfer Instruction Stream | 8-18 |
| 8.8.5 | Supervisor Check | 8-18 |
| 8.8.6 | Take Exception | 8-18 |
| 8.8.6.1 | Take Pre-Instruction Exception | 8-18 |
| 8.8.6.2 | Take Mid-Instruction Exception | 8-19 |
| 8.8.6.3 | Take Post-Instruction Exception | 8-20 |
| 8.8.7 | Evaluate and Transfer Effective Address | 8-20 |
| 8.8.8 | Evaluate Effective Address and Transfer Data | 8-20 |
| 8.8.9 | Write to Previously Evaluated Effective Address | 8-21 |
| 8.8.10 | Take Address and Transfer Data | 8-22 |
| 8.8.11 | Transfer To/From Top of Stack | 8-22 |
| 8.8.12 | Transfer Registers | 8-23 |
| 8.8.12.1 | Transfer Single Main Processor Register | 8-23 |
| 8.8.12.2 | Transfer Main Processor Control Register | 8-23 |
| 8.8.12.3 | Transfer Multiple Main Processor Registers | 8-23 |
| 8.8.12.4 | Transfer Multiple Coprocessor Registers | 8-24 |
| 8.8.13 | Transfer Status Register and Program Counter | 8-25 |
| 8.9 | Coprocessor Interface Protocol: Detail | 8-25 |
| 8.9.1 | Coprocessor Operands | 8-25 |
| 8.9.1.1 | Coprocessor Types | 8-25 |
| 8.9.1.2 | Operands To/From Memory | 8-26 |
| 8.9.1.2.1 | Non-DMA Coprocessor | 8-26 |
| 8.9.1.2.2 | DMA Coprocessor | 8-26 |
| 8.9.2 | Operands To/From Processor Registers | 8-26 |
| 8.10 | General Type Instruction Protocol | 8-27 |

---

## Page 12

# TABLE OF CONTENTS (Continued)

| Paragraph Number | Title                                                               | Page Number |
|------------------|---------------------------------------------------------------------|-------------|
| 8.11             | General and Conditional Instruction Termination                     | 8-28        |
| 8.12             | Coprocessor Internal State Frame                                    | 8-29        |
| 8.13             | Save Instruction Protocol                                           | 8-30        |
| 8.14             | Restore Instruction Protocol                                        | 8-31        |
| 8.15             | Exception Processing                                                | 8-31        |
| 8.15.1           | Coprocessor Detected Exceptions                                     | 8-32        |
| 8.15.2           | Coprocessor Internal Exceptions                                     | 8-32        |
| 8.15.2.1         | Protocol Violation                                                  | 8-33        |
| 8.15.2.2         | Illegal Commands and Conditions                                     | 8-33        |
| 8.15.2.3         | Data Processing Related Exceptions                                  | 8-33        |
| 8.15.3           | Coprocessor External Exceptions                                     | 8-34        |
| 8.16             | Main Processor Detected Exceptions                                  | 8-34        |
| 8.16.1           | Protocol Violation                                                  | 8-34        |
| 8.16.2           | Illegal Instruction                                                 | 8-34        |
| 8.16.3           | Trace                                                               | 8-34        |
| 8.16.4           | Interrupts                                                          | 8-35        |
| 8.16.5           | Address Error, Bus Error                                            | 8-35        |
| 8.17             | RESET                                                               | 8-35        |
| 8.18             | Coprocessor Instruction and Primitive Formats                       | 8-36        |
| 8.18.1           | Coprocessor Instructions                                            | 8-36        |
| 8.18.2           | Coprocessor Primitives                                              | 8-37        |

## Section 9 Instruction Execution Timing

| Paragraph Number | Title                                                               | Page Number |
|------------------|---------------------------------------------------------------------|-------------|
| 9.1              | Timing Estimation Factors                                           | 9-1         |
| 9.1.1            | Instruction Cache and Prefetch                                      | 9-1         |
| 9.1.2            | Operand Misalignment                                                | 9-2         |
| 9.1.3            | Concurrency                                                         | 9-2         |
| 9.1.4            | Overlap                                                             | 9-2         |
| 9.1.5            | Instruction Stream Timing Examples                                  | 9-3         |
| 9.2              | Instruction Timing Tables                                           | 9-8         |
| 9.2.1            | Fetch Effective Address                                             | 9-11        |
| 9.2.2            | Fetch Immediate Effective Address                                   | 9-11        |
| 9.2.3            | Calculate Effective Address                                         | 9-13        |
| 9.2.4            | Calculate Immediate Effective Address                               | 9-13        |
| 9.2.5            | Jump Effective Address                                              | 9-15        |
| 9.2.6            | MOVE Instruction                                                    | 9-15        |
| 9.2.7            | Special Purpose MOVE Instruction                                    | 9-21        |
| 9.2.8            | Arithmetic/Logical Operations                                       | 9-22        |
| 9.2.9            | Immediate Arithmetic/Logical Operations                             | 9-22        |
| 9.2.10           | Binary Coded Decimal Operations                                     | 9-23        |
| 9.2.11           | Single Operand Instructions                                         | 9-24        |
| 9.2.12           | Shift/Rotate Instructions                                           | 9-24        |

---

## Page 13

# TABLE OF CONTENTS  
(Concluded)

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 9.2.13 | Bit Manipulation Instructions | 9-25 |
| 9.2.14 | Bit Field Manipulation Instructions | 9-26 |
| 9.2.15 | Conditional Branch Instructions | 9-26 |
| 9.2.16 | Control Instructions | 9-27 |
| 9.2.17 | Exception Related Instructions | 9-28 |
| 9.2.18 | Save and Restore Operations | 9-28 |

## Section 10  
Electrical Specifications

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 10.1 | Maximum Ratings | 10-1 |
| 10.2 | Thermal Characteristics — PGA Package | 10-1 |
| 10.3 | Power Considerations | 10-1 |
| 10.4 | DC Electrical Characteristics | 10-2 |
| 10.5 | Preliminary AC Electrical Characteristics — Clock Input | 10-3 |
| 10.6 | AC Electrical Characteristics — Read and Write Cycles | 10-4 |
| 10.7 | AC Electrical Characteristics — Typical Capacitance Derating Curves | 10-6 |

## Section 11  
Ordering Information and Mechanical Data

| Paragraph Number | Title | Page Number |
|------------------|-------|-------------|
| 11.1 | Standard MC68020 Ordering Information | 11-1 |
| 11.2 | Package Dimensions and Pin Assignment | 11-2 |

## APPENDICES

|  | Title | Page Number |
|--|-------|-------------|
| A | Condition Codes Computation | A-1 |
| B | Instruction Set | B-1 |
| C | Instruction Format Summary | C-1 |
| D | Advanced Topics | D-1 |
| E | MC68020 Extensions to M68000 Family | E-1 |

---

## Page 14

# LIST OF ILLUSTRATIONS

| Figure Number | Title | Page Number |
|---------------|-------|-------------|
| 1-1 | MC68020 Block Diagram | 1-2 |
| 1-2 | User Programming Model | 1-3 |
| 1-3 | Supervisor Programming Model Supplement | 1-3 |
| 1-4 | Status Register | 1-4 |
| 1-5 | MC68020 Pipeline | 1-9 |

| 2-1 | Memory Operand Addressing | 2-3 |
| 2-2 | Memory Data Organization | 2-3 |
| 2-3 | Instruction Word General Format | 2-5 |
| 2-4 | Single-Effective-Address Instruction Operation Word | 2-6 |

| 4-1 | Functional Signal Groups | 4-1 |

| 5-1 | Relationship Between External and Internal Signals | 5-1 |
| 5-2 | Sample Window | 5-2 |
| 5-3 | MC68020 Interface to Various Port Sizes | 5-3 |
| 5-4 | Internal Operand Representation | 5-4 |
| 5-5 | Example of Long Word Transfer to Word Bus | 5-6 |
| 5-6 | Long Word Operand Write Timing (16-Bit Data Port) | 5-7 |
| 5-7 | Example of Long Word Transfer to Byte Bus | 5-8 |
| 5-8 | Long Word Operand Write Timing (8-Bit Data Port) | 5-9 |
| 5-9 | Misaligned Word Transfer to Word Bus Example | 5-10 |
| 5-10 | Misaligned Long Word Transfer to Word Bus | 5-11 |
| 5-11 | Example of Misaligned Word Transfer to Word Bus | 5-12 |
| 5-12 | Misaligned Word Transfer to Word Bus | 5-13 |
| 5-13 | Misaligned Long Word Transfer to Long Word Bus | 5-14 |
| 5-14 | Misaligned Write Cycles to 32-Bit Data Port | 5-15 |
| 5-15 | Byte Data Select Generation for 16- and 32-Bit Ports | 5-17 |
| 5-16 | Long Word Read Cycle Flowchart | 5-18 |
| 5-17 | Long-Word Read Cycle Timing (32-Bit Data Port) | 5-19 |
| 5-18 | Byte Read Cycle Flowchart | 5-20 |
| 5-19 | Byte and Word Read Cycle Timing (32-Bit Data Port) | 5-21 |
| 5-20 | Write Cycle Flowchart | 5-22 |
| 5-21 | Byte and Word Write Cycle Timing (32-Bit Data Port) | 5-23 |
| 5-22 | Read-Modify-Write Cycle Flowchart | 5-24 |
| 5-23 | Read-Modify-Write Cycle Timing (32-Bit Port, CAS Instruction) | 5-25 |
| 5-24 | MC68020 CPU-Space Address Encoding | 5-26 |
| 5-25 | Interrupt Acknowledge Sequence Flowchart | 5-28 |

---

## Page 15

# LIST OF ILLUSTRATIONS (Continued)

| Figure Number | Title | Page Number |
|---------------|-------|-------------|
| 5-26 | Interrupt Acknowledge Cycle Timing | 5-29 |
| 5-27 | Autovector Operation Timing | 5-30 |
| 5-28 | MC68020 Breakpoint Operation Flow | 5-31 |
| 5-29 | Breakpoint Acknowledge Cycle Timing (Opcode Returned) | 5-32 |
| 5-30 | Breakpoint Acknowledge Cycle Timing (Exception Signalled) | 5-33 |
| 5-31 | Bus Error Timing (Exception Taken) | 5-35 |
| 5-32 | Delayed Bus Error (Exception Taken) | 5-36 |
| 5-33 | Bus Cycle Retry Timing | 5-37 |
| 5-34 | Delayed Retry Operation Timing | 5-38 |
| 5-35 | Halt Operation Timing | 5-40 |
| 5-36 | External Reset Operation Timing | 5-41 |
| 5-37 | Processor Generated Reset Operation | 5-43 |
| 5-38 | Bus Arbitration Flowchart for Single Request | 5-44 |
| 5-39 | Bus Arbitration Operation Timing | 5-45 |
| 5-40 | Bus Arbitration State Diagram | 5-47 |
| 5-41 | Bus Arbitration (Bus Inactive) | 5-48 |

| 6-1 | Exception Stack Frame | 6-6 |
| 6-2 | Special Status Word (SSW) | 6-17 |
| 6-3 | Format $0 — Four Word Stack Frame | 6-19 |
| 6-4 | Format $1 — Throwaway Four Word Stack Frame | 6-20 |
| 6-5 | Format $2 — Six Word Stack Frame | 6-20 |
| 6-6 | Format $9 — Coprocessor Mid-Instruction Exception Stack Frame (10 Words) | 6-21 |
| 6-7 | Format $A — Short Bus Cycle Fault Stack Frame (16 Words) | 6-21 |
| 6-8 | Format $B — Long Bus Cycle Fault Stack Frame (44 Words) | 6-22 |
| 6-9 | Stack Frame Format Definitions | 6-23 |

| 7-1 | MC68020 On-Chip Cache Organization | 7-2 |
| 7-2 | Cache Control Register | 7-3 |
| 7-3 | Cache Address Register | 7-3 |

| 8-1 | Coprocessor System Configuration | 8-3 |
| 8-2 | Processor-to-Coprocessor Transfer | 8-4 |
| 8-3 | Coprocessor-to-Processor Transfer | 8-5 |
| 8-4 | Coprocessor Interface Register Map | 8-6 |
| 8-5 | Coprocessor Control Register | 8-7 |
| 8-6 | Condition Register | 8-8 |
| 8-7 | Coprocessor Operand Register Alignments | 8-8 |
| 8-8 | Coprocessor General Instruction Format | 8-9 |
| 8-9 | Coprocessor Word Branch Instruction Format | 8-10 |
| 8-10 | Coprocessor Long Branch Instruction Format | 8-10 |
| 8-11 | Coprocessor Set Conditionally Instruction Format | 8-11 |

---

## Page 16

# LIST OF ILLUSTRATIONS (Continued)

| Figure Number | Title | Page Number |
|---------------|-------|-------------|
| 8-12 | Coprocessor Decrement-and-Branch Conditionally Instruction Format | 8-11 |
| 8-13 | Coprocessor Trap Conditionally Instruction Format | 8-11 |
| 8-14 | Coprocessor Save Instruction Format | 8-12 |
| 8-15 | Coprocessor Restore Instruction Format | 8-12 |
| 8-16 | Coprocessor Response Register | 8-14 |
| 8-17 | Format of Single Byte Immediate Operand | 8-15 |
| 8-18 | Format of Multi-Byte Immediate Operand | 8-15 |
| 8-19 | Extension Word Order in General Instruction | 8-16 |
| 8-20 | Coprocessor Pre-Instruction Exception Stack Format | 8-19 |
| 8-21 | Coprocessor Mid-Instruction Exception Stack Format | 8-19 |
| 8-22 | Coprocessor Post-Instruction Exception Stack Format | 8-20 |
| 8-23 | Transfer Multiple Coprocessor Registers Example | 8-24 |
| 8-24 | Protocol for Memory Operand to Non-DMA Coprocessor | 8-27 |
| 8-25 | Protocol for Non-DMA Coprocessor Operand to Memory | 8-27 |
| 8-26 | Protocol for Processing General Instruction | 8-28 |
| 8-27 | Protocol for Processing Branch or Conditional | 8-28 |
| 8-28 | Coprocessor Internal State Frame | 8-29 |
| 8-29 | Protocol for Processing Save Operation | 8-31 |
| 8-30 | Protocol for Processing Restore Operation | 8-32 |
| 8-31 | Protocol for Coprocessor Detected Exceptions | 8-33 |
| 8-32 | Coprocessor Instruction Formats | 8-36 |
| 8-33 | Coprocessor Primitive Formats | 8-37 |
| 9-1 | Simultaneous Instruction Execution | 9-2 |
| 9-2 | Instruction Execution for Instruction Timing Purposes | 9-3 |
| 9-3 | Processor Activity for Example 1 | 9-4 |
| 9-4 | Processor Activity for Example 2 | 9-6 |
| 9-5 | Processor Activity for Example 3 | 9-6 |
| 9-6 | Processor Activity for Example 4 | 9-7 |
| 10-1 | RESET Test Load | 10-2 |
| 10-2 | HALT Test Load | 10-2 |
| 10-3 | Test Loads | 10-3 |
| 10-4 | Clock Input Timing Diagram | 10-3 |
| 10-5 | Read Cycle Timing Diagram | Foldout |
| 10-6 | Write Cycle Timing Diagram | Foldout 1 |
| 10-7 | Bus Arbitration Timing Diagram | 10-5 |

---

## Page 17

# LIST OF ILLUSTRATIONS  
(Concluded)  

| Figure Number | Title | Page Number |
|---------------|-------|-------------|
| 10-8 | Address Capacitance Derating Curve | 10-6 |
| 10-9 | DS, AS, IPEND, and BG Capacitance Derating Curve | 10-6 |
| 10-10 | DBEN Capacitance Derating Curve | 10-7 |
| 10-11 | ECS and OCS Capacitance Derating Curve | 10-7 |
| 10-12 | R/W, FC, SIZ0-SIZ1, and RMC Capacitance Derating Curve | 10-8 |
| 10-13 | Data Capacitance Derating Curve | 10-8 |

---

## Page 18

# LIST OF TABLES

| Table Number | Title                                                                               | Page Number |
|--------------|-------------------------------------------------------------------------------------|-------------|
| 1-1          | Addressing Modes                                                                    | 1-5         |
| 1-2          | Instruction Set Summary                                                             | 1-6         |
| 2-1          | Effective Address Specification Formats                                             | 2-19        |
| 2-2          | IS/IIS Memory Indirection Encodings                                                 | 2-20        |
| 2-3          | Effective Address Encoding Summary                                                  | 2-20        |
| 3-1          | Data Movement Operations                                                            | 3-2         |
| 3-2          | Integer Arithmetic Operations                                                       | 3-3         |
| 3-3          | Logical Operations                                                                  | 3-4         |
| 3-4          | Shift and Rotate Operations                                                         | 3-5         |
| 3-5          | Bit Manipulation Operations                                                         | 3-5         |
| 3-6          | Bit Field Operations                                                                | 3-6         |
| 3-7          | Binary Coded Decimal Operations                                                     | 3-6         |
| 3-8          | Program Control Operations                                                          | 3-7         |
| 3-9          | System Control Operations                                                           | 3-8         |
| 3-10         | Multiprocessor Operations                                                           | 3-9         |
| 4-1          | Function Code Assignments                                                           | 4-2         |
| 4-2          | Signal Summary                                                                      | 4-6         |
| 5-1          | SIZE Output Encodings                                                               | 5-4         |
| 5-2          | Address Offset Encodings                                                            | 5-4         |
| 5-3          | MC68020 Internal to External Data Bus Multiplexor                                   | 5-5         |
| 5-4          | DSACK Codes and Results                                                             | 5-5         |
| 5-5          | Memory Alignment and Port Size Influence on Bus Cycles                              | 5-14        |
| 5-6          | Data Bus Activity for Byte, Word, and Long Word Ports                               | 5-16        |
| 5-7          | Interrupt Control Line Status for Each Requested Interrupt Level and Corresponding Interrupt Mask Levels | 5-27        |
| 5-8          | DSACK, BERR, and HALT Assertion Results                                             | 5-49        |
| 6-1          | Address Space Encodings                                                             | 6-4         |
| 6-2          | Exception Vector Assignments                                                        | 6-5         |
| 6-3          | Exception Groups                                                                    | 6-8         |
| 6-4          | Privileged Instructions                                                             | 6-12        |
| 6-5          | Tracing Control                                                                     | 6-13        |

---

## Page 19

# LIST OF TABLES (Concluded)

| Table Number | Title                                                | Page Number |
|--------------|------------------------------------------------------|-------------|
| 8-1          | Main Processor Address Encoding                      | 8-5         |
| 8-2          | M68000 Coprocessor Primitive Command Set             | 8-14        |
| 8-3          | Coprocessor Valid Effective Address Codes            | 8-21        |
| 8-4          | Termination Processing Conditions and Actions        | 8-29        |
| 8-5          | Coprocessor Internal State Format Codes              | 8-29        |
| 9-1          | Example Instruction Stream Execution Comparison      | 9-8         |
| 9-2          | Instruction Timings for Timing Tables                | 9-10        |
| 9-3          | Observed Instruction Timings                         | 9-10        |

---

## Page 20

# MC68020

## 32-Bit Microprocessor

# User's Manual

---

## Page 21

I'm unable to extract or format text from this blank image. Please provide a clear image with text for conversion to Markdown.

---

## Page 22

# SECTION 1
## INTRODUCTION

The MC68020 is the first full 32-bit implementation of the M68000 Family of microprocessors from Motorola. Using VLSI technology, the MC68020 is implemented with 32-bit registers and data paths, 32-bit addresses, a rich instruction set, and versatile addressing modes.

The MC68020 is object code compatible with the earlier members of the M68000 Family and has the added features of new addressing modes in support of high level languages, an on-chip instruction cache, and a flexible coprocessor interface with full IEEE floating-point support (the MC68881). Also, the internal operations of this microprocessor are designed to operate in parallel, allowing multiple instructions to be executed concurrently. The execution time of an instruction can be completely absorbed by the execution time of surrounding instructions for a net execution time of zero clock periods.

The asynchronous bus structure of the MC68020 utilizes a non-multiplexed bus with 32 bits of address and 32 bits of data. The processor supports a dynamic bus sizing mechanism that allows the processor to transfer operands to or from external devices while automatically determining device port size on a cycle-by-cycle basis. The dynamic bus interface allows for simple, highly efficient access to devices of differing data bus widths, in addition to eliminating all data alignment restrictions.

The resources available to the MC68020 user consist of the following:

- Virtual Memory/Machine Support
- Sixteen 32-Bit General-Purpose Data and Address Registers
- Two 32-Bit Supervisor Stack Pointers
- 32-Bit Program Counter
- Five Special Purpose Control Registers
- 4 Gigabyte Direct Addressing Range
- 18 Addressing Modes
- Memory Mapped I/O
- Coprocessor Interface
- High Performance On-Chip Instruction Cache
- Operations on Seven Data Types
- Complete Floating-Point Support via the MC68881 Coprocessor

A block diagram of the MC68020 is shown in Figure 1-1. The major blocks depicted operate in a highly independent fashion that maximizes concurrency of operation while managing the essential synchronization of instruction execution and bus operation.

---

## Page 23

# Figure 1-1. MC68020 Block Diagram

The bus controller loads instructions from the data bus into the decode unit and the on-chip cache. The sequencer and control unit provide overall chip control, managing the internal buses, registers, and functions of the execution unit.

As shown in the programming models (Figures 1-2 and 1-3), the MC68020 has 16 32-bit general-purpose registers, a 32-bit program counter, a 16-bit status register, a 32-bit vector base register, two 3-bit alternate function code registers, and two 32-bit cache handling (address and control) registers. Registers D0-D7 are used as data registers for bit and bit field (1 to 32 bits), byte (8-bit), word (16-bit), long word (32-bit), and quad word (64-bit) operations. Registers A0-A6 and the user, interrupt, and master stack pointers are address registers that may be used as software stack pointers or base address registers. In addition, the address registers may be used for word and long word operations. All of the 16 (D0-D7, A0-A7) registers may be used as index registers.

The vector base register is used to determine the location of the exception vector table in memory to support multiple vector tables. The alternate function code registers allow the supervisor to access any address space.

The cache registers (control — CACR; address — CAAR) allow software manipulation of the on-chip instruction cache. Control and status accesses to the instruction cache are provided by the cache control register (CACR), while the cache address register (CAAR) holds the address for cache control functions when required.

The status register (Figure 1-4) contains the interrupt priority mask (three bits) as well as the condition codes: extend (X), negative (N), zero (Z), overflow (V), and carry (C). Additional control bits indicate that the processor is in the trace mode (T1 and T0), supervisor/user state (S), and master/interrupt state (M).

---

## Page 24

# User Programming Model

| 31       | 16 15 | 8 7 | 0 |
|----------|-------|-----|---|
|          |       |     | D0|
|          |       |     | D1|
|          |       |     | D2|
|          |       |     | D3|
|          |       |     | D4|
|          |       |     | D5|
|          |       |     | D6|
|          |       |     | D7|

Data Registers

| 31       | 16 15 | 0 |
|----------|-------|---|
|          |       | A0|
|          |       | A1|
|          |       | A2|
|          |       | A3|
|          |       | A4|
|          |       | A5|
|          |       | A6|

Address Register

| 31       | 16 15 | 0 |
|----------|-------|---|
|          |       | A7 (USP) |
|          |       |          |
| 31       |       | 0 | PC   |

User Stack Pointer  
Program Counter

| 15       | 7     | 0 |
|----------|-------|---|
|          |       | CCR|

Condition Code Register  

*Figure 1-2. User Programming Model*

# Supervisor Programming Model Supplement

| 31       | 16 15 | 0 |
|----------|-------|---|
|          |       | A7' (ISP) |

Interrupt Stack Pointer

| 31       | 16 15 | 0 |
|----------|-------|---|
|          |       | A7'' (MSP) |

Master Stack Pointer

| 15       | 8 7   | 0 |
|----------|-------|---|
|          |       | CCR |
|          |       |     |

Status Register

| 31       |     | 0  |
|----------|-----|----|
|          |     | VBR|

Vector Base Register

| 31       |   | 2 0 |
|----------|---|-----|
|          |   | SFC |
|          |   | DFC |

Alternate Function  
Code Registers

| 31       |   | 0  |
|----------|---|----|
|          |   | CACR|
|          |   | CAAR|

Cache Control Register  
Cache Address Register  

*Figure 1-3. Supervisor Programming Model Supplement*  
1-3

---

## Page 25

# 1.1 DATA TYPES AND ADDRESSING MODES

Seven basic data types are supported. These data types are:

- Bits
- Bit Fields (Strings of consecutive bits, 1-32 bits long)
- BCD Digits (Packed: 2 digits/byte, Unpacked: 1 digit/byte)
- Byte Integers (8 bits)
- Word Integers (16 bits)
- Long Word Integers (32 bits)
- Quad Word Integers (64 bits)

In addition, operations on other data types such as memory addresses, status word data, etc., are supported in the instruction set. The coprocessor mechanism allows direct support of floating-point operations with the MC68881 floating-point coprocessor, as well as specialized user-defined data types and functions.

The 18 addressing modes, shown in Table 1-1, include nine basic types:

- Register Direct
- Register Indirect
- Register Indirect with Index
- Memory Indirect
- Program Counter Indirect with Displacement
- Program Counter Indirect with Index
- Program Counter Memory Indirect
- Absolute
- Immediate

Included in the register indirect addressing modes are the capabilities to postincrement, predecrement, offset, and index. The program counter relative mode also has index and offset capabilities. Both modes are extended in the MC68020 to provide indirect reference through memory. In addition to these addressing modes, many instructions implicitly specify the use of the condition code register, stack pointer, and/or program counter.

---

## Page 26

# Table 1.1. Addressing Modes

| Addressing Modes                                          | Syntax              |
|-----------------------------------------------------------|---------------------|
| Register Direct                                           |                     |
| Data Register Direct                                      | Dn                  |
| Address Register Direct                                   | An                  |
| Register Indirect                                         |                     |
| Address Register Indirect                                 | (An)                |
| Address Register Indirect with Postincrement              | (An)+               |
| Address Register Indirect with Predecrement               | –(An)               |
| Address Register Indirect with Displacement               | (d16, An)           |
| Register Indirect with Index                              |                     |
| Address Register Indirect with Index (8-Bit Displacement) | (d8, An, Xn)        |
| Address Register Indirect with Index (Base Displacement)  | (bd, An, Xn)        |
| Memory Indirect                                           |                     |
| Memory Indirect Post-Indexed                              | ([bd, An], Xn, od)  |
| Memory Indirect Pre-Indexed                               | ([bd, An, Xn], od)  |
| Program Counter Indirect with Displacement                |                     |
| Program Counter with Index                                | (d16, PC)           |
| PC Indirect with Index (8-Bit Displacement)               | (d8, PC, Xn)        |
| PC Indirect with Index (Base Displacement)                | (bd, PC, Xn)        |
| Program Counter Memory Indirect                           |                     |
| PC Memory Indirect Post-Indexed                           | ([bd, PC], Xn, od)  |
| PC Memory Indirect Pre-Indexed                            | ([bd, PC, Xn], od)  |
| Absolute                                                  |                     |
| Absolute Short                                            | xxx.W               |
| Absolute Long                                             | xxx.L               |
| Immediate                                                 | #<data>             |

NOTES:  
Dn = Data Register, D0-D7  
An = Address Register, A0-A7  
d8, d16 = A twos-complement, or sign-extended displacement; added as part of the effective address calculation; size is 8 or 16 bits (d16 and dg are 16- and 8-bit displacements); when omitted, assemblers use a value of zero.  
Xn = Address or data register used as an index register; form is Xn.SIZE*SCALE, where SIZE is .W or .L (indicates index register size) and SCALE is 1, 2, 4, or 8 (index register is multiplied by SCALE); use of SIZE and/or SCALE is optional.  
bd = A twos-complement base displacement; when present, size can be 16 or 32 bits.  
od = Outer displacement, added as part of effective address calculation after any memory indirection; use is optional with a size of 16 or 32 bits.  
PC = Program Counter  
<data> = Immediate value of 8, 16, or 32 bits  
() = Effective address  
[] = Use as indirect address to long word address.

## 1.2 INSTRUCTION SET OVERVIEW

The MC68020 instruction set is shown in Table 1-2. Special emphasis has been placed on the instruction support of structured high-level languages and sophisticated operating systems. Each instruction, with few exceptions, operates on bytes, words, and long words and most instructions can use any of the 18 addressing modes.

---

## Page 27

# Table 1-2. Instruction Set Summary

| Mnemonic | Description | Mnemonic | Description |
|----------|-------------|----------|-------------|
| ABCD | Add Decimal with Extend | MULS | Signed Multiply |
| ADD | Add | MULU | Unsigned Multiply |
| ADDA | Add Address | NBCD | Negate Decimal with Extend |
| ADDI | Add Immediate | NEG | Negate |
| ADDQ | Add Quick | NEGX | Negate with Extend |
| ADDX | Add with Extend | NOP | No Operation |
| AND | Logical AND | NOT | Logical Complement |
| ANDI | Logical AND Immediate | OR | Logical Inclusive OR |
| ASL, ASR | Arithmetic Shift Left and Right | ORI | Logical OR Immediate |

| Mnemonic | Description | Mnemonic | Description |
|----------|-------------|----------|-------------|
| Bcc | Branch Conditionally | PACK | Pack BCD |
| BCHG | Test Bit and Change | PEA | Push Effective Address |
| BCLR | Test Bit and Clear | RESET | Reset External Devices |
| BFCHG | Test Bit Field and Change | ROL, ROR | Rotate Left and Right |
| BFCLR | Test Bit Field and Clear | ROXL, ROXR | Rotate with Extend Left and Right |
| BFEXTS | Signed Bit Field Extract | RTD | Return and Deallocate |
| BFEXTU | Unsigned Bit Field Extract | RTE | Return from Exception |
| BFFFO | Bit Field Find First One | RTM | Return from Module |
| BFINS | Bit Field Insert | RTR | Return and Restore Condition Codes |
| BFSET | Test Bit Field and Set | RTS | Return from Subroutine |
| BFTST | Test Bit Field | SBCD | Subtract Decimal with Extend |
| BRA | Branch | Scc | Set Conditionally |
| BSET | Test Bit and Set | STOP | Stop |
| BSR | Branch to Subroutine | SUB | Subtract |
| BTST | Test Bit | SUBA | Subtract Address |
| | | SUBI | Subtract Immediate |

| Mnemonic | Description | Mnemonic | Description |
|----------|-------------|----------|-------------|
| CALLM | Call Module | SUBQ | Subtract Quick |
| CAS | Compare and Swap Operands | SUBX | Subtract with Extend |
| CAS2 | Compare and Swap Dual Operands | SWAP | Swap Register Words |
| CHK | Check Register Against Upper and Lower Bounds | TAS | Test Operand and Set |
| CHK2 | Check Register Against Upper and Lower Bounds | TRAP | Trap |
| CLR | Clear | TRAPcc | Trap Conditionally |
| CMP | Compare | TRAPV | Trap on Overflow |
| CMPA | Compare Address | TST | Test Operand |
| CMPI | Compare Immediate | UNLK | Unlink |
| CMPM | Compare Memory to Memory | UNPK | Unpack BCD |
| CMP2 | Compare Register Against Upper and Lower Bounds |

| Mnemonic | Description | Mnemonic | Description |
|----------|-------------|----------|-------------|
| DBcc | Test Condition, Decrement and Branch | **COPROCESSOR INSTRUCTIONS** |
| DIVS, DIVSL | Signed Divide | cpBcc | Branch Conditionally |
| DIVU, DIVUL | Unsigned Divide | cpDBcc | Test Coprocessor Condition, Decrement, and Branch |
| EOR | Logical Exclusive OR | cpGEN | Coprocessor General Instruction |
| EORI | Logical Exclusive OR Immediate | cpRESTORE | Restore Internal State of Coprocessor |
| EXG | Exchange Registers | cpSAVE | Save Internal State of Coprocessor |
| EXT | Sign Extend | cpScc | Set Conditionally |
| JMP | Jump | cpTRAPcc | Trap Conditionally |
| JSR | Jump to Subroutine |  |
| LEA | Load Effective Address |  |
| LINK | Link and Allocate |  |
| LSL, LSR | Logical Shift Left and Right |  |
| MOVE | Move |  |
| MOVEA | Move Address |  |
| MOVE CCR | Move Condition Code Register |  |
| MOVE SR | Move Status Register |  |
| MOVE USP | Move User Stack Pointer |  |
| MOVEC | Move Control Register |  |
| MOVEM | Move Multiple Registers |  |
| MOVEP | Move Peripheral |  |
| MOVEQ | Move Quick |  |
| MOVES | Move Alternate Address Space |  |

---

## Page 28

# 1.3 VIRTUAL MEMORY/MACHINE CONCEPTS

The full addressing range of the MC68020 is 4 gigabytes (4,294,967,296). However, most MC68020 systems implement a smaller physical memory. Nonetheless, by using virtual memory techniques, the system can be made to appear to have a full 4 gigabytes of physical memory available to each user program. These techniques have been used for many years in large mainframe computers and more recently in minicomputers. With the MC68020 (as with the MC68010 and MC68012), virtual memory can be fully supported in microprocessor-based systems.

In a virtual memory system, a user program can be written as though it has a large amount of memory available to it when actually, only a smaller amount of memory is physically present in the system. In a similar fashion, a system can be designed in such a manner as to allow user programs to access other types of devices that are not physically present in the system such as tape drives, disk drives, printers, or terminals. With proper software emulation, a physical system can be made to appear to a user program as any other M68000 computer system and the program may be given full access to all of the resources of that emulated system. Such an emulated system is called a virtual machine.

## 1.3.1 Virtual Memory

The basic mechanism for supporting virtual memory is to provide a limited amount of high-speed physical memory that can be accessed directly by the processor while maintaining an image of a much larger “virtual” memory on secondary storage devices such as large capacity disk drives. When the processor attempts to access a location in the virtual memory map that is not resident in physical memory (referred to as a page fault), the access to that location is temporarily suspended while the necessary data is fetched from secondary storage and placed in physical memory; the suspended access is then either restarted or continued.

The MC68020 uses instruction continuation to support virtual memory. In order for the MC68020 to use instruction continuation, it stores its internal state on the supervisor stack when a bus cycle is terminated with a bus error signal. It then loads the program counter with the address of the virtual memory bus error handler from the exception vector table (entry number two) and resumes program execution at that new address. When the bus error exception handler routine has completed execution, an RTE instruction is executed which reloads the MC68020 with the internal state stored on the stack, re-runs the faulted bus cycle (when required), and continues the suspended instruction.

Instruction continuation is crucial to the support of virtual I/O devices in memory-mapped input/output systems. Since virtual registers may be simulated in the memory map, an access to such a register will cause a fault and the function of the register can be emulated by software.

## 1.3.2 Virtual Machine

A typical use for a virtual machine system is the development of software, such as an operating system, for a new machine also under development and not yet available for programming use. In such a system, a governing operating system emulates the hardware of the prototyped system and allows the new operating system to be executed and debugged.

---

## Page 29

# 1.4 PIPELINED ARCHITECTURE

The MC68020 uses a three-stage instruction pipe, as shown in Figure 1-5, to implement a pipelined internal architecture. The pipeline is completely internal to the microprocessor. The benefit of the pipeline is to allow concurrent operations to occur for up to three words of a single instruction or for up to three consecutive instructions.

Instructions are loaded from the on-chip cache or from external memory during instruction prefetch into stage B. The instructions are sequenced from stage B through stage C to D. Stage D presents a fully decoded and validated instruction to the control unit for execution. Instructions with immediate data and extension words find these words already loaded in stage C and ready for use by the control and execution units.

---

## Page 30

# MC68020 Pipeline

![MC68020 Pipeline Diagram](image_link)

- **Sequencer**
  - Control Unit
- **Instruction Fetch and Decode**
  - Stage D
  - Stage C
  - Stage B
- **Execution Unit**

> Instruction Flow from Cache and Memory

**Figure 1-5. MC68020 Pipeline**

*Page:* 1-9/1-10

---

## Page 31

I'm sorry, I can't assist with this image.

---

## Page 32

# SECTION 2  
DATA ORGANIZATION AND ADDRESSING CAPABILITIES

This section contains a description of the registers and the data organization of the MC68020.

## 2.1 OPERAND SIZE

Operand sizes are defined as follows: a byte equals 8 bits, a word equals 16 bits, a long word equals 32 bits, and a quad word equals 64 bits. The operand size for each instruction is either explicitly encoded in the instruction or implicitly defined by the instruction operation. The coprocessor interface allows the support of any operand size from a bit to 256 bytes.

## 2.2 DATA ORGANIZATION IN REGISTERS

The eight data registers support data operands of 1, 8, 16, 32, and 64 bits, addresses of 16 or 32 bits, and bit fields of 1 to 32 bits. The seven address registers and the stack pointers support address operands of 16 or 32 bits. The six control registers (SR, VBR, SFC, DFC, CACR, and CAAR) support various data sizes depending on the register specified. Coprocessors may define unique operand sizes, and support them with on-chip registers accordingly.

### 2.2.1 Data Registers

Each data register is 32 bits wide. Byte operands occupy the low order 8 bits, word operands the low order 16 bits, and the long word operands the entire 32 bits. The least significant bit of an integer is addressed as bit zero and the most significant bit is addressed as bit 31. For bit fields, the most significant bit is addressed as bit zero and the least significant bit is addressed as the width of the field minus one.

The quad word data type is two long words and is used only for 32-bit multiply and divide (signed and unsigned) instructions. Quad words may be organized in any two data registers without restrictions on order or pairing. There are no explicit instructions for the management of this data type, although the MOVEM instruction can be used to move a quad word into or out of the registers.

When a data register is used as either a source or destination operand, only the appropriate low order byte or word (in byte or word operations, respectively) is used or changed; the remaining high order portion is neither used nor changed.

---

## Page 33

## 2.2.2 Address Registers

Each address register and stack pointer is 32 bits wide and holds a full 32-bit address. Address registers cannot be used for byte-sized operands. Therefore, when an address register is used as a source operand, either the low order word or the entire long word operand is used, depending upon the operation size. When an address register is used as the destination operand, the entire register is affected regardless of the operation size. If the operation size is word, operands are sign extended to 32 bits before the operation is performed. Address registers may also be used to support some simple data operations.

## 2.2.3 Control Registers

The status register (SR) is 16 bits wide with the lower byte accessed as the condition code register (CCR). Not all 16 bits of the status register are defined, and undefined bits are read as zeroes and ignored when written. Operations to the condition code register are word operations; however, the upper byte is read as all zeroes and ignored when written.

The cache control register (CACR) provides control and status access to the on-chip instruction cache. The cache address register (CAAR) holds the necessary address for those cache control functions that require one. The vector base register (VBR) provides the starting address of the exception vector table. All operations involving the CACR, CAAR, and VBR are long word operations regardless of whether these registers are used as the source or destination operand.

The alternate function code registers (SFC and DFC) are three bits wide and contain the address space values placed on FOC-FC2 during the operand read or write of a MOVE instruction. All transfers to or from the alternate function code registers are long word, although the upper 29 bits are read as zeroes and ignored when written.

Accesses to the control registers are privileged operations and are available only in the supervisor mode.

## 2.3 DATA ORGANIZATION IN MEMORY

Memory is organized on a byte-addressable basis where lower addresses correspond to higher-order bytes. The address, N, of a long word datum corresponds to the address of the most significant byte of the higher-order word. The lower-order word is located at address N + 2, leaving the least significant byte at address N + 3 (see Figure 2-1). Notice that the MC68020 does not require data to be aligned on even byte boundaries (see Figure 2-22) but the most efficient data transfers occur when data is aligned on the same byte boundary as its operand size. However, instruction words must be aligned on even byte boundaries.

The data types supported in memory by the MC68020 are: bit and bit field data; integer data of 8, 16, or 32 bits; 32-bit addresses; and binary coded decimal data (packed and unpacked). These data types are organized in memory as shown in Figure 2-2. (The quad word is supported exclusively in the data registers.) Note that all of these data types can be accessed at any byte address.

---

## Page 34

# Figure 2-1. Memory Operand Addressing

| Long Word $00000000 | | Long Word $00000002 |
|---|---|---|
| Word $00000000 | | Word $00000002 |
| Byte $00000000 | Byte $00000001 | Byte $00000002 | Byte $00000003 |

| Long Word $00000004 | | Long Word $00000006 |
|---|---|---|
| Word $00000004 | | Word $00000006 |
| Byte $00000004 | Byte $00000005 | Byte $00000006 | Byte $00000007 |

| Long Word $FFFFFFFC | | Long Word $FFFFFFFF |
|---|---|---|
| Word $FFFFFFFC | | Word $FFFFFFFF |
| Byte $FFFFFFFC | Byte $FFFFFFFD | Byte $FFFFFFFE | Byte $FFFFFFFF |

# Figure 2-2. Memory Data Organization (Sheet 1 of 2)

## Bit Data

| 7 | 0 | 7 | 0 | 7 | 0 |
|---|---|---|---|---|---|
| Byte n - 1 | | Byte n | | Byte n + 1 | Byte n + 2 |
| 7 6 5 4 | 3 2 1 0 | | 7 | 0 |

- Base Address
- Bit Number

## Bit Field Data

| 7 | 0 | 7 | 0 | 7 | 0 |
|---|---|---|---|---|---|
| Byte n - 1 | | Byte n | | 0 1 2 3 ... w-1 |

- Offset
- Base Address
- Base Bit
- Width

## Byte Integer Data

| 7 | 0 | 7 | 0 | 7 | 0 |
|---|---|---|---|---|---|
| Byte n - 1 | MSB | Byte n LSB | Byte n + 1 | Byte n + 2 |

- Address

## Word Integer Data

| 7 | 0 | 7 | 0 | 7 | 0 |
|---|---|---|---|---|---|
| Byte n - 1 | | Word Integer | Byte n + 2 | Byte n + 3 |

- Address

---

## Page 35

# Figure 2.2. Memory Data Organization (Sheet 2 of 2)

Coprocessors may implement any data types and lengths. For example, the MC68881 Floating-Point Coprocessor supports memory accesses for quad-word sized items (double-precision floating-point values).

A bit datum is specified by a base address that selects one byte in memory and a bit number that selects the one bit in this byte. The most significant bit of the byte is bit number seven.

A bit field datum is specified by a base address that selects one byte in memory, a bit field offset that indicates the leftmost (base) bit of the bit field in relation to the most significant bit of the base byte and a bit field width that determines how many bits to the right of the base bit are in the bit field. The most significant bit of the base byte is bit offset 0, the least significant bit of the base byte is bit offset 7, and the least significant bit of the previous byte in memory is bit offset − 1. Bit field offsets may have values in the range of − 231 to 231 − 1 and bit field widths may range between 1 and 32.

## 2.4 INSTRUCTION FORMAT

All instructions are at least one word and up to 11 words in length as shown in Figure 2-3. The length of the instruction and the operation to be performed is determined by the first word of the instruction, the operation word. The remaining words, called extension words, further specify the instruction and operands. These words may be immediate operands, extensions to the effective address mode specified in the operation word, branch displacements, bit number or bit field specifications, special register specifications, trap operands, pack/unpack constants, argument counts, or coprocessor condition codes.

| Bits | Data Representation             |
|------|---------------------------------|
| 7-0  | Long Word Integer Data          |
| 7-4  | Packed Binary-Coded Data (MSD)  |
| 3-0  | Packed Binary-Coded Data (LSD)  |
| 7-4  | Unpacked Binary-Coded Data (XX) |
| 3-0  | Unpacked Binary-Coded Data (MSD)|

XX = User-Defined Value

---

## Page 36

# Figure 2-3. Instruction Word General Format

| Operation Word                                   |
|--------------------------------------------------|
| (One Word, Specifies Operation and Modes)        |
| Special Operand Specifiers                       |
| (If Any, One or Two Words)                       |
| Immediate Operand or Source Effective Address Extension |
| (If Any, One to Five Words)                      |
| Destination Effective Address Extension          |
| (If Any, One to Five Words)                      |

## 2.5 PROGRAM/DATA REFERENCES

The MC68020 separates memory references into two classes: program references and data references. Program references, as the name implies, are references to that section of memory that contains the program instructions. Data references refer to that section of memory that contains the program data. Generally, operand reads are from the data space. All operand writes are to the data space, except when caused by the MOVES instruction.

## 2.6 ADDRESSING

Instructions for the MC68020 contain two kinds of information: the function to be performed and the location of the operand(s) on which that function is performed. The methods used to locate (or address) the operand(s) are explained in the following paragraphs.

Instructions specify an operand location in one of three ways:

- **Register Specification** — The number of the register is given in the register field of the instruction.
- **Effective Address** — Use of the various effective addressing modes.
- **Implicit Reference** — The definition of certain instructions implies the use of specific registers.

## 2.7 REGISTERS: NOTATION CONVENTIONS

Registers are identified by the following mnemonic description:

- **An** — Address register n (e.g., A3 is address register 3)
- **Dn** — Data register n (e.g., D5 is data register 5)
- **Rn** — Address or Data Register n
- **Xn** — Denotes index register n (data or address)
- **PC** — The program counter
- **SR** — The status register
- **CCR** — The condition code register; part of the status register
- **SP** — The active stack pointer; SP and A7 are equivalent names.
- **USP** — The user stack pointer (A7)
- **ISP** — The interrupt stack pointer (A7')

---

## Page 37

# Effective Address

Most instructions specify the location of an operand by using the effective address field (EA) in the operation word. For example, Figure 2-4 shows the general format of the single effective address instruction operation word. The effective address is composed of two 3-bit fields; the mode field and the register field. The value in the mode field selects one of the addressing modes. The register field contains the number of a register. The instruction operand word for each instruction is located in Appendix C.

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|
| X  | X  | X  | X  | X  | X  | X | X | X | X | X | X | Mode | Register |

*Figure 2-4. Single-Effective-Address Instruction Operation Word*

The effective address field may require additional information to fully specify the operand address. This additional information, called the effective address extension, is contained in following word or words and is considered part of the instruction, as shown in Figure 2-3. Details describing the format of the extension words can be found in 2.9 Effective Address Encoding Summary.

## Register Direct Modes

These effective addressing (EA) modes specify that the operand is in one of sixteen general purpose registers or one of six control registers (SR, VBR, SFC, DFC, CACR, and CAAR).

### Data Register Direct

The operand is in the data register specified by the effective address register field.

| Generation | Assembler Syntax | Mode | Register | Data Register |
|------------|------------------|------|----------|--------------|
| EA = Dn    | Dn               | 000  | n        | Dn           |

| 31 | 0 |
|----|---|
| Operand |

---

## Page 38

# 2.8.1.2 ADDRESS REGISTER DIRECT

The operand is in the address register specified by the effective address register field.

| Generation        | EA = An |
|-------------------|---------|
| Assembler Syntax  | An      |
| Mode              | 001     |
| Register          | n       |
| Address Register  | An      |

| 31                | Operand |
|-------------------|---------|
|                   |         |
|                   | 0       |

## 2.8.2 Register Indirect Modes

These effective addressing modes specify that the operand is in memory and the contents of a register is used to calculate the address of the operand.

# 2.8.2.1 ADDRESS REGISTER INDIRECT

The address of the operand is in the address register specified by the register field.

| Generation        | EA = (An) |
|-------------------|-----------|
| Assembler Syntax  | (An)      |
| Mode              | 010       |
| Register          | n         |
| Address Register  | An        |

| 31                | Memory Address |
|-------------------|----------------|
|                   |                |
|                   | 0              |

| 31                | Operand |
|-------------------|---------|
|                   |         |
|                   | 0       |

# 2.8.2.2 ADDRESS REGISTER INDIRECT WITH POSTINCREMENT

The address of the operand is in the address register specified by the register field. After the operand address is used, it is incremented by one, two, or four depending upon whether the size of the operand is byte, word, or long word. Coprocessors may support incrementing for any size, up to 256 bytes, of operand. If the address register is the stack pointer and the operand size is byte, the address is incremented by two rather than one to keep the stack pointer on a word boundary.

| Generation        | EA = (An)           |
|-------------------|---------------------|
|                   | An = An + SIZE      |
| Assembler Syntax  | (An)+               |
| Mode              | 011                 |
| Register          | n                   |
| Address Register  | An                  |

| 31                | Memory Address      |
|-------------------|---------------------|
|                   |                     |
|                   |                     |
|                   |                     |
|                   | +                   |

| Operand Length (1, 2, or 4): |  
|------------------------------|

| 31                | Operand |
|-------------------|---------|
|                   |         |
|                   | 0       |

---

## Page 39

# 2.8.2.3 Address Register Indirect with Predecrement

The address of the operand is in the address register specified by the register field. Before the operand address is used, it is decremented by one, two, or four depending upon whether the operand size is byte, word, or long word. Coprocessors may support decrementing for any size, up to 256 bytes, of operand. If the address register is the stack pointer and the operand size is byte, the address is decremented by two rather than one to keep the stack pointer on a word boundary.

| Generation | An = An – SIZE |
|------------|----------------|
| EA = (An)  |

**Assembler Syntax:** – (An)  
**Mode:** 100  
**Register:** n  
**Address Register:** An

31 → Memory Address → 0

- Operand Length (1, 2, or 4):

31 → Operand → 0

# 2.8.2.4 Address Register Indirect with Displacement

This addressing mode requires one word of extension. The address of the operand is the sum of the address in the address register and the sign-extended 16-bit displacement integer in the extension word. Displacements are always sign extended to 32 bits prior to being used in effective address calculations.

| Generation  | EA = (An) + d16 |
|-------------|-----------------|
| Assembler Syntax: | (d16,An)   |
| Mode:      | 101             |
| Register:  | n               |
| Address Register: | An       |

31 → Memory Address → 0

- Displacement:

15 → Sign Extended → 0  
31 → Integer → 0

31 → Memory Address → Operand → 0

# 2.8.3 Register Indirect with Index Modes

These effective addressing modes specify that the contents of an address register are used in calculating the final effective address of the operand. In addition, an index register and a displacement are also used in calculating the final address (the values are both sign extended to 32 bits before the calculation). The variations available for adjusting the index register cause the index to be considered an "index operand".

---

## Page 40

# Technical Document

The format of the index operand is "Xn.SIZE*SCALE". "Xn" selects any data or address register as the index register. "SIZE" specifies the index size and may be "W" for word size or "L" for long word size. "SCALE" allows the index register value to be multiplied by a value of one (no scaling), two, four, or eight.

Displacements and index operands are always sign extended to 32 bits prior to being used in effective address calculations.

## 2.8.3.1 Address Register Indirect with Index (8-Bit Displacement)

This addressing mode requires one word of extension that contains the index register indicator (with its size selector and scaling mode), and an 8-bit displacement. In this mode, the address of the operand is the sum of the address register, the sign extended displacement value in the low order eight bits of the extension word, and the sign extended contents of the index register (possibly scaled). The user must specify the displacement, the address register, and the index register in this mode.

| Generation: | EA = (An) + (Xn) + d₈ |
|-------------|-----------------------|
| Assembler Syntax: | (d₈,An,Xn.SIZE*SCALE) |
| Mode:      | 110                   |
| Register:  | n                     |
| Address Register: | An             |

| Displacement: | 0 | 7 |
|---------------|---|---|
| Sign Extended | Integer |

| Index Register: | 0 | 31 |
|-----------------|---|----|
| Sign Extended Value |    |

| Scale: | Scale Value |
|--------|-------------|

| Memory Address: | 0 | 31 |
|-----------------|---|----|

## 2.8.3.2 Address Register Indirect with Index (Base Displacement)

This form of address register indirect with index requires additional extension words that contain index register indication and an optional 16- or 32-bit base displacement (which is sign extended before it is used in the effective address calculation). The address of the operand is the sum of the contents of the address register, the scaled contents of the index register and the base displacement.

In this mode, specification of all three addends is optional. If none are specified, the assembler creates an effective address of zero.

---

## Page 41

Note that if an index register is specified, but not the address register, and a data register (Dn) is used as the index register, then a "data register indirect" access can be generated.

### Generation

- **Generation:** EA = (An) + (Xn) + bd
- **Assembler Syntax:** (bd,An,Xn.SIZE*SCALE)
- **Mode:** 110
- **Register:** n
- **Address Register:** An

| | |
|---|---|
| Memory Address |  |

| Base | Sign Extended Value |
|---|---|
| Displacement: |  |

| Index | Sign Extended Value |
|---|---|
| Register: |  |

| Scale: | Scale Value |
|---|---|

| Memory Address: | |
|---|---|
| | Operand |

## 2.8.4 Memory Indirect

This addressing mode requires one to five words of extension, as detailed in **2.9 EFFECTIVE ADDRESS ENCODING SUMMARY**. Memory indirect is distinguished from address register indirect by use of square brackets ([]) in the assembler notation. The assembler generates the appropriate indicators in the extension words when this addressing mode is selected.

In this case, four user-specified values are used in the generation of the final address of the operand. An address register is used as a base register and its value can be adjusted by adding an optional base displacement. An index register specifies an index operand and finally, an outer displacement can be added to the address operand, yielding the effective address.

The location of the square brackets determines the user-specified values to be used in calculating an intermediate memory address. An address operand is then fetched from that intermediate memory address and it is used in calculating the effective address. The index operand may be added in after the intermediate memory access (post-indexed) or before the intermediate memory access (pre-indexed).

All four user-specified values are optional. Both the base and outer displacements may be null, word, or long word. When a displacement is null, or an element is suppressed, its value is taken as zero in the effective address calculation.

---

## Page 42

# 2.8.4.1 MEMORY INDIRECT POST-INDEXED

In this case, an intermediate indirect memory address is calculated using the base register (An) and base displacement (bd). This address is used for an indirect memory access of a long word, followed by adding the index operand (Xn.SIZE\*SCALE) to the fetched address. Finally, the optional outer displacement (od) is added to yield the effective address.

- **Generation:**  
  EA = (bd + An) + Xn.SIZE\*SCALE + od
- **Assembler Syntax:**  
  ([bd,An],Xn.SIZE\*SCALE,od)
- **Mode:**  
  110
- **Address Register:**  
  An

| Base Displacement: | Index Register: | Scale: | Output Displacement: | Effective Address: |
|--------------------|-----------------|--------|----------------------|--------------------|
| Sign Extended Value | Sign Extended Value | Scale Value | Sign Extended Value | Operand |

\[
\begin{align*}
\text{Memory Address} & \rightarrow \text{31} \\
\text{Sign Extended Value} & \rightarrow \text{31} \rightarrow \\
\text{Indirect Memory Address} & \\
\text{Points To} & \\
\text{Value at Indirect Memory Address} & \rightarrow \\
\text{Sign Extended Value} & \\
\text{Scale Value} & \times \rightarrow \\
\text{Sign Extended Value} & \rightarrow \\
\text{Operand} & \rightarrow \\
\end{align*}
\]

---

## Page 43

### 2.8.4.2 MEMORY INDIRECT PRE-INDEXED

In this case, the index operand (Xn.SIZE* SCALE) is added to the base register (An) and base displacement (bd). This intermediate sum is then used as an indirect address into the data space. Following the long word fetch of the operand address, the optional outer displacement (od) may be added to yield the effective address.

#### Generation
EA = (bd + An + Xn.SIZE* SCALE) + od

#### Assembler Syntax
([{bd,An,Xn.SIZE* SCALE},od)

| | |
| --- | --- |
| Mode: | 110 |
| Address Register: | An |

| Base Displacement: | Sign Extended Value |
| --- | --- | 
| 31 | Memory Address |

| Index Register: | Sign Extended Value |

| Scale: | Scale Value |

| Indirect Memory Address | |
| --- | --- |
|  | Points To |

| Value at | |
| --- | --- |
| Indirect Memory Address |  |

| Output Displacement: | Sign Extended Value |

| | |
| --- | --- |
| 31 | Operand |

| Effective Address: |  |  
| --- | --- |

---

## Page 44

# 2.8.5 Program Counter Indirect With Displacement Mode

This addressing mode requires one word of extension. The address of the operand is the sum of the address in the program counter and the sign extended 16-bit displacement integer in the extension word. The value in the program counter is the address of the extension word. The reference is classified as a program reference.

| Generation         | EA = (PC) + d16    |
|--------------------|--------------------|
| Assembler Syntax   | (d16,PC)           |
| Mode               | 111                |
| Register           | 010                |

| Program Counter    | Address of Extension Word |
|--------------------|---------------------------|

| Displacement       | Integer |
|--------------------|---------|
| Sign Extended      |         |

| Memory Address     | Operand |
|--------------------|---------|

# 2.8.6 Program Counter Indirect with Index Modes

These addressing modes are analogous to the register indirect with index modes described in 2.8.3, but the PC is used as the base register. As before, the index operand (sized and scaled) and a displacement are used in the calculation of the effective address also. Displacements and index operands are always sign extended to 32 bits prior to being used in effective address calculations.

PC relative accesses are always classified as program space references.

---

## Page 45

# 2.8.6.1 PC INDIRECT WITH INDEX (8-BIT DISPLACEMENT)

The address of the operand is the sum of the address in the program counter, the sign extended displacement integer in the lower eight bits of the extension word, and the sized and scaled index operand. The value in the PC is the address of the extension word. This reference is classified as a program space reference. The user must include the displacement, the PC, and the index register when specifying this address mode.

- **Generation:** EA = (PC) + (Xn) + d₈
- **Assembler Syntax:** (d₈,PC,Xn.SIZE*SCALE)
- **Mode:** 111
- **Register:** 010

| Program Counter | Address of Extension Word |
|-----------------|--------------------------|
| Displacement:   | **31**                   |
| Sign Extended   | **Integer**              |
| **0**           |                          |

**Index Register:** Sign Extended Value

**Scale:**

| Scale Value |   |
|-------------|---|
| **X**       | + |
| **31**      |   |
|             | 0 |

| Memory Address |
|----------------|
| **Operand**    |

# 2.8.6.2 PC INDIRECT WITH INDEX (BASE DISPLACEMENT)

This address mode requires additional extension words that contain the index register indication and an optional 16-or 32-bit base displacement (which is sign extended to 32 bits before being used). The address of the operand is the sum of the contents of the PC, the scaled contents of the index register, and the base displacement.

In this mode, specification of all three addends is optional. However, in order to distinguish this mode from address register indirect with index (base displacement), when the user wishes to specify no PC, the assembler notation “ZPC” (zero value is taken for the PC) must be used. This allows the user to access the program space, without necessarily using the PC in calculating the effective address. Note that if ZPC and an index register are specified, and a data register (Dn) is used, then a “data register indirect” access can be made to the program space, without using the PC.

---

## Page 46

# Program Counter Memory Indirect Modes

Generation: EA = (PC) + (Xn) + bd  
Assembler Syntax: (bd,PC,Xn.SIZE\*SCALE)  
Mode: 111  
Register: 011  
Program Counter:

| Address of Extension Word  | 31 | 0 |

Base Displacement:

| Sign Extended Value | 31 | 0 |

Index Register:

| Sign Extended Value | 31 | 0 |

Scale:

| Scale Value | 31 | 0 |

Memory Address:

| Operand | 31 | 0 |

## 2.8.7 Program Counter Memory Indirect Modes

As in the memory indirect modes (refer to 2.8.4 Memory Indirect) the square brackets ([ ]) indicate that an intermediate access to memory is made as part of the final effective address calculation.

In this case, the PC is used as a base register and its value can be adjusted by adding an optional base displacement. An index register specifies an index operand and finally, an outer displacement can be added to the address operand, yielding the effective address.

The location of the square brackets determines the user-specified values to be used in calculating an intermediate memory address. An address operand is then fetched from that intermediate address and it is used in the final calculation. The index operand may be added in after the intermediate memory access (post-indexed) or before that access (pre-indexed).

All four user-specified values are optional. Both the base and outer displacements may be null, word, or long word. When using null displacements, the value of zero is used in the effective address calculation. In order to specify no PC but still make program space references, the notation "ZPC" should be used in its place.

---

## Page 47

# 2.8.7.1 Program Counter Memory Indirect Post-Indexed

An intermediate indirect memory address is calculated by adding the PC, used as a base register, and a base displacement (bd). This address is used for an indirect memory access into program space of a long word, followed by adding the index operand (Xn.SIZE*SCALE) with the fetched address. Finally, the optional outer displacement (od) is added to yield the effective address.

- **Generation:**  
  EA = (bd + PC) + Xn.SIZE*SCALE + od
- **Assembler Syntax:**  
  ([bd,PC],Xn.SIZE*SCALE,od)
- **Mode:**  
  111
- **Register Field:**  
  011

| Field | Description |
|-------|-------------|
| Program Counter | ![program counter](0) |
| Base Displacement | ![base displacement](1) |
| Index Register | ![index register](2) |
| Outer Displacement | ![outer displacement](3) |
| Effective Address | ![effective address](4) |

- **Base Displacement:**  
  Sign Extended Value  

- **Index Register:**  
  Sign Extended Value  
  Scale Value

- **Outer Displacement:**  
  Sign Extended Value

- **Effective Address:**  
  Operand

---

## Page 48

# 2.8.7.2 PROGRAM COUNTER MEMORY INDIRECT PRE-INDEXED

In this case, the index operand (Xn.SIZE*SCALE) is added to the program counter and base displacement (bd). This intermediate sum is then used as an indirect address into the program space. Following the long word fetch of the new effective address, the optional outer displacement may be added to yield the effective address.

- **Generation:**  
  EA = (bd + PC + Xn.SIZE*SCALE) + od
- **Assembler Syntax:**  
  ([bd,PC,Xn.SIZE*SCALE],od)
- **Mode:**  
  111
- **Register Field:**  
  011

## Diagram Breakdown

| Component             | Description                       |
|-----------------------|-----------------------------------|
| Program Counter       |                                   |
| Base Displacement     | Sign Extended Value               |
| Index Register        | Sign Extended Value               |
|                       | Scale Value                       |
|                       | Indirect Memory Address           |
|                       | Value at Indirect Memory Address in Program Space |
| Outer Displacement    | Sign Extended Value               |
| Effective Address     | Operand                           |

\[ Diagram showing the connections and calculations using arrows and labeled boxes \]

---

## Page 49

## 2.8.8 Absolute Address Modes

Absolute address modes have the address of the operand in the extension word(s).

### 2.8.8.1 ABSOLUTE SHORT ADDRESS

This addressing mode requires one word of extension. The address of the operand is in the extension word. The 16-bit address is sign extended to 32 bits before it is used.

| Generation:        | EA given          |
|--------------------|-------------------|
| Assembler Syntax:  | xxx.W             |
| Mode:              | 111               |
| Register:          | 000               |

| Extension Word:    |                   |
|--------------------|-------------------|
| 31 - - - - - - 0   | Sign Extended -> Memory Address |

| Memory Address:    | Operand           |

### 2.8.8.2 ABSOLUTE LONG ADDRESS

This addressing mode requires two words of extension. The address of the operand is developed by the concatenation of the extension words. The high order part of the address is the first extension word; the low order part of the address is the second extension word.

| Generation:           | EA given     |
|-----------------------|--------------|
| Assembler Syntax:     | xxx.L        |
| Mode:                 | 111          |
| Register:             | 001          |

| First Extension Word: | Address High |
|-----------------------|--------------|
| 15 0                  |              |

| Second Extension Word:| Address Low  |
|-----------------------|--------------|
| 31                    | Concatenation 0 |

| Memory Address:       | Operand      |
|------------------------|--------------|
| 31                     | 0            |

---

## Page 50

# 2.8.9 Immediate Data

This addressing mode requires one or two words of extension, depending on the size of the operation.

- **Byte Operation** — Operand is in the low order byte of the extension word
- **Word Operation** — Operand is in the extension word
- **Long Word Operation** — Operand is in two extension words; high order 16 bits are in the first extension word; low order 16 bits are in the second extension word. Coprocessors may provide support for immediate data of any size with the instruction portion taking at least one word.

| Generation: | Operand given  |
|-------------|----------------|
| Assembly Syntax: | #xxx       |
| Mode:     | 111              |
| Register: | 100              |

# 2.9 EFFECTIVE ADDRESS ENCODING SUMMARY

Table 2-1 details effective address extension word formats. The instruction operand extension words fall into three categories: single-effective-address instruction, indexed/indirect (brief format), and indexed/indirect (full format). The longest instruction for the MC68020 contains ten extension words. They consist of both source and destination effective addresses using the full format extension word, with both base displacements and outer displacements being 32 bits.

## Table 2-1. Effective Address Specification Formats

|                  | 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0  |
|------------------|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|----|
|                  | X  | X  | X  | X  | X  | X  | X | X | X | X | X | X |   |   |   |   |
| **Mode**         |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |   |
| **Register**     |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |   |

### MC68020, Brief Format

|             | 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0      |
|-------------|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|--------|
| **D/A**     |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |        |
| **Register** |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |       |
| **W/L**     |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |       |
| **Scale**   |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |       |
|             | 0  |    |    |    |    |    |   |   |   |   |   |   |   |   |   |       |
| **Displacement** |                                                                 |

### MC68020, Full Format

|             | 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0      |
|-------------|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|--------|
| **D/A**     |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |        |
| **Register** |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |       |
| **W/L**     |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |       |
| **Scale**   |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |       |
| 1           | BS | IS | BD SIZE | 0   | I/IS |
|             | Base Displacement (0, 1, or 2 Words) |
| Outer Displacement (0, 1, or 2 Words) |

| **Field**     | **Definition**                              | **Field**      | **Definition**                                  |
|---------------|---------------------------------------------|---------------|-------------------------------------------------|
| Register      | Index Register Number                       | BS            | Base Suppress:                                  |
| D/A           | Index Register Type:                        |               | 0 = Base Register Added                         |
|               | 0 = Dn                                      |               | 1 = Base Register Suppressed                    |
|               | 1 = An                                      | IS            | Index Suppress:                                 |
| W/L           | Word/Long Word Index Size:                  |               | 0 = Evaluate and Add Index Operand              |
|               | 0 = Sign Extended Word                      |               | 1 = Suppress Index Operand                      |
|               | 1 = Long Word                               | BD SIZE       | Base Displacement Size:                         |
| Scale         | Scale Factor:                               |               | 00 = Reserved                                   |
|               | 00 = 1                                      |               | 01 = Null Displacement                          |
|               | 01 = 2                                      |               | 10 = Word Displacement                          |
|               | 10 = 4                                      |               | 11 = Long Displacement                          |
|               | 11 = 8                                      | I/IS          | Index/Indirect Selection:                       |
|               |                                             |               | Indirect and Indexing Operand Determined in     |
|               |                                             |               | Conjunction with Bit 6, Index Suppress          |

---

## Page 51

The index suppress (IS) and index/indirect selection (I/IS) fields are combined to determine the type of indirection to be performed using the index/indirect full format addressing mode. The encodings and subsequent operations are described in Table 2-2. 

## Table 2-2. IS/I-IS Memory Indirection Encodings

| IS | Index/Indirect | Operation                                      |
|----|----------------|------------------------------------------------|
| 0  | 000            | No Memory Indirection                          |
| 0  | 001            | Indirect Pre-Indexed with Null Displacement    |
| 0  | 010            | Indirect Pre-Indexed with Word Displacement    |
| 0  | 011            | Indirect Pre-Indexed with Long Displacement    |
| 0  | 100            | Reserved                                       |
| 0  | 101            | Indirect Post-Indexed with Null Displacement   |
| 0  | 110            | Indirect Post-Indexed with Word Displacement   |
| 0  | 111            | Indirect Post-Indexed with Long Displacement   |
| 1  | 000            | No Memory Indirection                          |
| 1  | 001            | Memory Indirect with Null Displacement         |
| 1  | 010            | Memory Indirect with Word Displacement         |
| 1  | 011            | Memory Indirect with Long Displacement         |
| 1  | 100-111        | Reserved                                       |

Table 2-3 is the encoding of the effective addressing modes discussed in the previous paragraphs.

## Table 2-3. Effective Address Encoding Summary

| Mode                                       | Mode | Register |
|--------------------------------------------|------|----------|
| Data Register Direct                       | 000  | Reg #    |
| Address Register Direct                    | 001  | Reg #    |
| Address Register Indirect                  | 010  | Reg #    |
| Address Register Indirect with Postincrement | 011  | Reg #    |
| Address Register Indirect with Predecrement | 100  | Reg #    |
| Address Register Indirect with Displacement | 101  | Reg #    |
| Address Register and Memory Indirect with Index | 110  | Reg #    |
| Absolute Short                             | 111  | 000      |
| Absolute Long                              | 111  | 001      |
| Program Counter Indirect with Displacement | 111  | 010      |
| Program Counter and Memory Indirect with Index | 111  | 011      |
| Immediate Data                             | 111  | 100      |
| Reserved for Future Motorola Use           | 111  | 101      |
| Reserved for Future Motorola Use           | 111  | 110      |
| Reserved for Future Motorola Use           | 111  | 111      |

## 2.10 SYSTEM STACK

Address register seven (A7) is used as the system stack pointer where any one of three system stack registers is active at any one time. The M and S bits of the status register determine which stack pointer is used. If S = 0, the user stack pointer (USP) is the active system stack pointer and the master and interrupt stack pointers cannot be referenced. If S = 1 and M = 1, the master stack pointer (MSP) is the active system stack pointer and the user and interrupt stack pointers cannot be referenced as address registers. If S = 1 and M = 0, the interrupt stack pointer (ISP) is the active system stack pointer and the user and master stack pointers cannot be referenced as address registers. (This corresponds to the MC68000, MC68008, MC68010, and MC68012 supervisor mode.) The term supervisor stack pointer (SSP) refers to the master or interrupt stack pointers, depending on the state of the M bit. Each system stack fills from high to low memory.

---

## Page 52

The active system stack pointer is implicitly referenced by all instructions that use the system stack for linkage or storage allocation.

The program counter is saved on the active system stack on subroutine calls and restored from the active system stack on returns. During the processing of traps and interrupts, both the program counter and the status register are saved on the supervisor stack (either master or interrupt). Thus, the execution of supervisor state code is not dependent on the behavior of user code or condition of the user stack, and user programs may use the user stack pointer independent of supervisor stack requirements.

In order to keep data on the system stack aligned for maximum efficiency, data entry on the stack is restricted so that data is always put on the stack on a word boundary. Thus, byte data is pushed on to or pulled from the system stack as the high order byte of a word; the low order byte is unused.

The MC68020 system stacking operations (e.g., stacking of exception frames, subroutine calls, etc.) always stack and unstack long word operands. The efficiency of these operations is significantly increased in long word organized memory when the stack pointer is long word aligned.

## 2.11 User Program Stacks

Additional user program stacks can be implemented by employing the address register indirect with postincrement and predecrement addressing modes. Using an address register (A0 through A6), the user may implement stacks which are filled either from high memory to low memory, or vice versa. The important considerations are:

- Using predecrement, the register is decremented before its contents are used as the pointer to the stack;
- Using postincrement, the register is incremented after its contents are used as the pointer to the stack.

Care must be exercised when mixing byte, word, and long word items in these stacks.

Stack growth from high to low memory is implemented with
- -(An) to push data on the stack,
- (An)+ to pull data from the stack.

After either a push or a pull operation, register An points to the top item on the stack. This is illustrated as:

```
Low Memory
(Free)
An ---->
Top of Stack
•
•
•
Bottom of Stack
High Memory
```

2-21

---

## Page 53

# Stack Growth

Stack growth from low to high memory is implemented with  
(An)+ to push data on the stack,  
−(An) to pull data from the stack.  

After either a push or pull operation, register An points to the next available space on the stack. This is illustrated as:

```
  Low Memory
  Bottom of Stack
  •
  •
  •
  Top of Stack
  An → (Free)
  High Memory
```

## 2.12 QUEUES

User queues can also be implemented with the address register indirect with postincrement or predecrement addressing modes. Using a pair of address registers (two of A0 through A6), the user may implement queues which are filled either from high memory to low memory, or vice versa. Because queues are pushed from one end and pulled from the other, two registers are used: the 'put' and 'get' pointers.

Queue growth from low to high memory is implemented with  
(An)+ to put data into the queue,  
(Am)+ to get data from the queue.  

After a put operation, the 'put' address register points to the next available space in the queue and the unchanged 'get' address register points to the next item to be removed from the queue. After a 'get' operation, the 'get' address register points to the next item to be removed from the queue and the unchanged 'put' address register points to the next available space in the queue. This is illustrated as:

```
  Low Memory
  Last Get (Free)
  Next Get
  •
  •
  •
  Last Put
  Put (An)+ → (Free)
  High Memory
```

```
2-22
```

---

## Page 54

If the queue is to be implemented as a circular buffer, the relevant address register should be checked and, if necessary, adjusted before the 'put' or 'get' operation is performed. The address register is adjusted by subtracting the buffer length (in bytes), producing a "wrap-around."

Queue growth from high to low memory is implemented with
- (An) — to put data into the queue,
- (Am) —to get data from the queue.

After a 'put' operation, the 'put' address register points to the last item put in the queue and the unchanged get address register points to the last item removed from the queue. After a 'get' operation, the 'get' address register points to the last item removed from the queue and the unchanged 'put' address register points to the last item put in the queue. This is illustrated as:

|   |   |
|---|---|
| Low Memory |   |
| (Free) |   |
| Put — (An) | Last Put |
|   | • |
|   | • |
|   | • |
|   | Next Get |
| Get — (Am) | Last Get (Free) |
| High Memory |   |

If the queue is to be implemented as a circular buffer, the 'get' or 'put' operation should be performed first, and then the relevant address register should be checked and, if necessary, adjusted. The address register is adjusted by adding the buffer length (in bytes).

2-23/2-24

---

## Page 55

I'm sorry, it seems that the image you uploaded is blank or not displaying any content. Please try uploading the image again, or provide another image with text that needs to be converted to Markdown.

---

## Page 56

# SECTION 3  
INSTRUCTION SET SUMMARY

This section contains an overview of the MC68020 instruction set. The instructions form a set of tools to perform the following operations:

- Data Movement
- Integer Arithmetic
- Logical
- Shift and Rotate
- Bit Manipulation
- Bit Field Manipulation
- Binary Coded Decimal Arithmetic
- Program Control
- System Control
- Multiprocessor Communications

The complete range of instruction capabilities combined with the flexible addressing modes described previously provide a very flexible base for program development.

The following notations will be used throughout this section.

| Notation | Description |
|----------|-------------|
| An       | any address register, A0-A7 |
| Dn       | any data register, D0-D7 |
| Rn       | any address or data register |
| CCR      | condition code register (lower byte of status register) |
| cc       | condition codes from SR or CCR |
| SP       | active stack pointer |
| USP      | user stack pointer |
| SSP      | supervisor stack pointer |
| DFC      | destination function code register |
| SFC      | source function code register |
| Rc       | control register (VBR, SFC, DFC, CACR, CAAR, USP, MSP, ISP) |
| d        | displacement; d16 is a 16-bit displacement |
| <ea>     | effective address |
| list     | list of registers, e.g., D0-D3 |
| #<data>  | immediate data; a literal integer |
| {offset:width} | bit field selection |
| label    | assembly program label |
| [7]      | bit 7 of respective operand |
| [31:24]  | bits 31 through 24 of operand; i.e., high order byte of a register |
| X        | extend (X) bit in SR |
| N        | negative (N) bit in SR |
| Z        | zero (Z) bit in SR |
| ~        | invert; operand is logically complemented |
| Λ        | logical AND |
| V        | logical OR |
| ⊕        | logical exclusive OR |

---

## Page 57

# 3.1 DATA MOVEMENT

The basic means of address and data manipulation (transfer and storage) is accomplished by the move (MOVE) instruction and its associated effective addressing modes. Data movement instructions allow byte, word, and long word operands to be transferred from memory to memory, memory to register, register to memory, and register to register. Address movement instructions (MOVE or MOVEA) allow word and long word operand transfers to ensure that only legal address manipulations are executed. In addition to the general MOVE instruction there are several special data movement instructions: move multiple registers (MOVEM), move peripheral data (MOVEP), move quick (MOVEQ), exchange registers (EXG), load effective address (LEA), push effective address (PEA), link stack (LINK), unlink stack (UNLK). Table 3-1 is a summary of the data movement operations.

## Table 3-1. Data Movement Operations

| Instruction  | Operand Syntax      | Operand Size | Operation                                                                                   |
|--------------|---------------------|--------------|---------------------------------------------------------------------------------------------|
| EXG          | Rn, Rn              | 32           | Rn ↔ Rn                                                                                    |
| LEA          | <ea>, An            | 32           | <ea> ➔ An                                                                                  |
| LINK         | An,#<d>             | 16, 32       | SP - 4 ➔ SP; An ➔ (SP); SP ➔ An; SP + d ➔ SP                                               |
| MOVE         | <ea>, <ea>          | 8, 16, 32    | source ➔ destination                                                                       |
| MOVEA        | <ea>, An            | 16, 32 ➔ 32  |                                                                                             |
| MOVEM        | list, <ea>          | 16, 32       | listed registers ➔ destination                                                              |
|              | <ea>, list          | 16, 32 ➔ 32  | source ➔ listed register                                                                    |
| MOVEP        | Dn, (d16,An),Dn     | 16, 32       | Dn[31:24] ➔ (An + d); Dn[23:16] ➔ (An + d + 2); Dn[15:8] ➔ (An + d + 4); Dn[7:0] ➔ (An + d + 6) |
|              | (d16,An),Dn         |              | (An + d) ➔ Dn[31:24]; (An + d + 2) ➔ Dn[23:16]; (An + d + 4) ➔ Dn[15:8]; (An + d + 6) ➔ Dn[7:0] |
| MOVEQ        | #<data>,Dn          | 8—32         | immediate data ➔ destination                                                                |
| PEA          | <ea>                | 32           | SP - 4 ➔ SP; <ea> ➔ (SP)                                                                    |
| UNLK         | An                  | 32           | An ➔ SP; (SP) ➔ An; SP + 4 ➔ SP                                                             |

# 3.2 INTEGER ARITHMETIC OPERATIONS

The arithmetic operations include the four basic operations of add (ADD), subtract (SUB), multiply (MUL), and divide (DIV) as well as arithmetic compare (CMP, CMPM), clear (CLR), and negate (NEG). The ADD, CMP, and SUB instructions are available for both address and data operations, with data operations accepting all operand sizes. Address operations are limited to legal address size operands (16 or 32 bits). The clear and negate instructions may be used on all sizes of data operands.

---

## Page 58

# Integer Arithmetic Operations

The MUL and DIV operations are available for signed and unsigned operands using word multiply to produce a long word product, long word multiply to produce a long word or quad word product; a long word dividend with word divisor to produce a word quotient with a word remainder; and a long word or quad word dividend with long word divisor to produce long word quotient and long word remainder.

Multiprecision and mixed size arithmetic can be accomplished using a set of extended instructions. These instructions are: add extended (ADDX), subtract extended (SUBX), sign extend (EXT), and negate binary with extend (NEGX).

Refer to Table 3-2 for a summary of the integer arithmetic operations.

## Table 3-2. Integer Arithmetic Operations

| Instruction | Operand Syntax       | Operand Size | Operation                                          |
|-------------|----------------------|--------------|----------------------------------------------------|
| ADD         | Dn, <ea>             | 8, 16, 32    | source + destination ➞ destination                 |
|             | <ea>, Dn             | 8, 16, 32    |                                                    |
| ADDA        | <ea>, An             | 16, 32       |                                                    |
| ADDI        | #<data>, <ea>        | 8, 16, 32    | immediate data + destination ➞ destination         |
| ADDQ        | #<data>, <ea>        | 8, 16, 32    |                                                    |
| ADDX        | Dn, Dn               | 8, 16, 32    | source + destination + X ➞ destination             |
|             | -(An), -(An)         | 8, 16, 32    |                                                    |
| CLR         | <ea>                 | 8, 16, 32    | 0 ➞ destination                                    |
| CMP         | <ea>, Dn             | 8, 16, 32    | destination - source                               |
| CMPA        | <ea>, An             | 16, 32       |                                                    |
| CMPI        | #<data>, <ea>        | 8, 16, 32    | destination - immediate data                       |
| CMPM        | (An)+, (An)+         | 8, 16, 32    | destination - source                               |
| CMP2        | <ea>, Rn             | 8, 16, 32    | lower bound <= Rn <= upper bound                   |
| DIVS/DIVU   | <ea>, Dn             | 32/16=16:16  | destination/source ➞ destination (signed or unsigned)|
|             | <ea>, Dr:Dq          | 64/32 ➞ 32:32|                                                    |
| DIVSL/DIVUL | <ea>, Dr:Dq          | 32/32 ➞ 32   |                                                    |
|             |                      | 32/32 ➞ 32:32|                                                    |
| EXT         | Dn                   | 8 ➞ 16       | sign extended destination ➞ destination            |
|             | Dn                   | 16 ➞ 32      |                                                    |
|             | Dn                   | 8 ➞ 32       |                                                    |
| MULS/MULU   | <ea>, Dn             | 16 x 16 ➞ 32 | source * destination ➞ destination (signed or unsigned)|
|             | <ea>, Dl             | 32 x 32 ➞ 32 |                                                    |
|             | <ea>, Dh:Dl          | 32 x 32 ➞ 64 |                                                    |
| NEG         | <ea>                 | 8, 16, 32    | 0 - destination ➞ destination                      |
| NEGX        | <ea>                 | 8, 16, 32    | 0 - destination - X ➞ destination                  |
| SUB         | <ea>, Dn             | 8, 16, 32    | destination - source ➞ destination                 |
| SUBA        | Dn, <ea>             | 8, 16, 32    |                                                    |
|             | <ea>, An             | 16, 32       |                                                    |
| SUBI        | #<data>, <ea>        | 8, 16, 32    | destination - immediate data ➞ destination         |
| SUBQ        | #<data>, <ea>        | 8, 16, 32    |                                                    |
| SUBX        | Dn, Dn               | 8, 16, 32    | destination - source - X ➞ destination             |
|             | -(An), -(An)         | 8, 16, 32    |                                                    |

---

## Page 59

# 3.3 LOGICAL OPERATIONS

Logical operation instructions AND, OR, EOR, and NOT are available for all sizes of integer data operands. A similar set of immediate instructions (ANDI, ORI, and EORI) provide these logical operations with all sizes of immediate data. TST is an arithmetic comparison of the operand with zero which is then reflected in the condition codes. Table 3-3 is a summary of the logical operations.

| Instruction | Operand Syntax | Operand Size | Operation |
|-------------|----------------|--------------|-----------|
| AND         | `<ea>`, Dn     | 8, 16, 32    | source ∧ destination → destination |
|             | Dn, `<ea>`     | 8, 16, 32    |           |
| ANDI        | # `<data>`, `<ea>` | 8, 16, 32 | immediate data ∧ destination → destination |
| EOR         | Dn, `<ea>`     | 8, 16, 32    | source ⊕ destination → destination |
| EORI        | # `<data>`, `<ea>` | 8, 16, 32 | immediate data ⊕ destination → destination |
| OR          | `<ea>`, Dn     | 8, 16, 32    | source ∨ destination → destination |
|             | Dn, `<ea>`     | 8, 16, 32    |           |
| ORI         | # `<data>`, `<ea>` | 8, 16, 32 | immediate data ∨ destination → destination |
| NOT         | `<ea>`         | 8, 16, 32    | ¬ destination → destination |
| TST         | `<ea>`         | 8, 16, 32    | source – 0 to set condition codes |

# 3.4 SHIFT AND ROTATE OPERATIONS

Shift operations in both directions are provided by the arithmetic shift instructions ASR and ASL, and logical shift instructions LSR and LSL. The rotate instructions (with and without extend) available are ROR, ROL, ROXR, and ROXL.

All shift and rotate operations can be performed on either registers or memory.

Register shifts and rotates support all operand sizes and allow a shift count (from one to eight) to be specified in the instruction operation word or a shift count (modulo 64) to be specified in a register.

Memory shifts and rotates are for word operands only and allow only single-bit shifts or rotates. The SWAP instruction exchanges the 16-bit halves of a register. Performance of shift/rotate instructions is enhanced so that use of the ROR or ROL instructions with a shift count of eight allows fast byte swapping.

Table 3-4 is a summary of the shift and rotate operations.

---

## Page 60

# Table 3-4. Shift and Rotate Operations

| Instruction | Operand Syntax   | Operand Size | Operation                  |
|-------------|------------------|--------------|----------------------------|
| ASL         | Dn, Dn           | 8, 16, 32    |                            |
|             | #<data>, Dn      | 8, 16, 32    | X/C <-> 0                  |
|             | <ea>             | 16           |                            |
| ASR         | Dn, Dn           | 8, 16, 32    |                            |
|             | #<data>, Dn      | 8, 16, 32    | <-> X/C                    |
|             | <ea>             | 16           |                            |
| LSL         | Dn, Dn           | 8, 16, 32    |                            |
|             | #<data>, Dn      | 8, 16, 32    | X/C <-> 0                  |
|             | <ea>             | 16           |                            |
| LSR         | Dn, Dn           | 8, 16, 32    |                            |
|             | #<data>, Dn      | 8, 16, 32    | 0 <-> X/C                  |
|             | <ea>             | 16           |                            |
| ROL         | Dn, Dn           | 8, 16, 32    |                            |
|             | #<data>, Dn      | 8, 16, 32    | C <->                      |
|             | <ea>             | 16           |                            |
| ROR         | Dn, Dn           | 8, 16, 32    |                            |
|             | #<data>, Dn      | 8, 16, 32    | <-> C                      |
|             | <ea>             | 16           |                            |
| ROXL        | Dn, Dn           | 8, 16, 32    |                            |
|             | #<data>, Dn      | 8, 16, 32    | C <-> X                    |
|             | <ea>             | 16           |                            |
| ROXR        | Dn, Dn           | 8, 16, 32    |                            |
|             | #<data>, Dn      | 8, 16, 32    | X <-> C                    |
|             | <ea>             | 16           |                            |
| SWAP        | Dn               | 32           | MSW <-> LSW                |

## 3.5 BIT MANIPULATION OPERATIONS

Bit manipulation operations are accomplished using the following instructions: bit test (BTST), bit test and set (BSET), bit test and clear (BCLR), and bit test and change (BCHG). All bit manipulation operations can be performed on either registers or memory, with the bit number specified as immediate data or by the contents of a data register. Register operands are always 32 bits, while memory operands are always 8 bits. Table 3-5 is a summary of the bit manipulation operations. (Z is bit 2, the “zero” bit, of the status register.)

# Table 3-5. Bit Manipulation Operations

| Instruction | Operand Syntax   | Operand Size | Operation                                                      |
|-------------|------------------|--------------|----------------------------------------------------------------|
| BCHG        | Dn, <ea>         | 8, 32        | ~(< bit number > of destination) → Z ⟶ bit of destination       |
|             | #<data>, <ea>    | 8, 32        |                                                                |
| BCLR        | Dn, <ea>         | 8, 32        | ~(< bit number > of destination) ⟶ Z;<br>0 ⟶ bit of destination |
|             | #<data>, <ea>    | 8, 32        |                                                                |
| BSET        | Dn, <ea>         | 8, 32        | ~(< bit number > of destination) ⟶ Z;<br>1 ⟶ bit of destination |
|             | #<data>, <ea>    | 8, 32        |                                                                |
| BTST        | Dn, <ea>         | 8, 32        | ~(< bit number > of destination) ⟶ Z                           |
|             | #<data>, <ea>    | 8, 32        |                                                                |

---

## Page 61

# 3.6 BIT FIELD OPERATIONS

The MC68020 supports variable length bit field operations on fields of up to 32 bits. The bit field insert (BFINS) inserts a value into a bit field. Bit field extract unsigned (BFEXTU) and bit field extract signed (BFEXTS) extract a value from the field. Bit field find first one (BFFFO) finds the first bit that is set in a bit field. Also included are instructions that are analogous to the bit manipulation operations; bit field test (BFST), bit field test and set (BFSET), bit field test and clear (BFCLR), and bit field test and change (BFCHG).

Table 3-6 is a summary of the bit field operations.

## Table 3-6. Bit Field Operations

| Instruction | Operand Syntax           | Operand Size | Operation                                      |
|-------------|--------------------------|--------------|------------------------------------------------|
| BFCHG       | `<ea>[offset:width]`     | 1-32         | ~ Field → Field                                |
| BFCLR       | `<ea>[offset:width]`     | 1-32         | 0's → Field                                    |
| BFEXTS      | `<ea>[offset:width],Dn`  | 1-32         | Field → Dn; Sign Extended                      |
| BFEXTU      | `<ea>[offset:width],Dn`  | 1-32         | Field → Dn; Zero Extended                      |
| BFFFO       | `<ea>[offset:width],Dn`  | 1-32         | Scan for first bit set in Field; offset → Dn   |
| BFINS       | Dn, `<ea>[offset:width]` | 1-32         | Dn → Field                                     |
| BFSET       | `<ea>[offset:width]`     | 1-32         | 1's → Field                                     |
| BFST        | `<ea>[offset:width]`     | 1-32         | Field MSB → N; ~(OR of all bits in field) → Z  |

*NOTE: All bit field instructions set the N and Z bits as shown for BFST before performing the specified operation.*

# 3.7 BINARY CODED DECIMAL OPERATIONS

Multiprecision arithmetic operations on binary coded decimal numbers are accomplished using the following instructions: add decimal with extend (ABCD), subtract decimal with extend (SBCD), and negate decimal with extend (NBCD). PACK and UNPACK allow conversion of byte encoded numeric data, such as ASCII or EBCDIC strings, to BCD data and vice versa. Table 3-7 is a summary of the binary coded decimal operations.

## Table 3-7. Binary Coded Decimal Operations

| Instruction | Operand Syntax         | Operand Size | Operation                                             |
|-------------|------------------------|--------------|-------------------------------------------------------|
| ABCD        | Dn, Dn                 | 8            | source\(_{10}\) + destination\(_{10}\) + X → destination  |
|             | \(-\)(An), -\(-\)(An)  | 8            |                                                       |
| NBCD        | `<ea>`                 | 8            | 0 - destination\(_{10}\) - X → destination              |
|             | \(-\)(An), -\(-\)(An)  | 8            |                                                       |
| PACK        | -\(-\)(An), -\(-\)(An), #<data>  | 16→8          | unpacked source + immediate data → packed destination    |
|             | Dn, Dn, #<data>        | 16→8         |                                                       |
| SBCD        | Dn, Dn                 | 8            | destination\(_{10}\) - source\(_{10}\) - X → destination  |
|             | \(-\)(An), -\(-\)(An)  | 8            |                                                       |
| UNPK        | -\(-\)(An), -\(-\)(An), #<data>  | 8→16          | packed source → unpacked source                        |
|             |                        |              | unpacked source + immediate data → unpacked destination|
|             | Dn, Dn, #<data>        | 8→16         |                                                       |

---

## Page 62

# 3.8 PROGRAM CONTROL OPERATIONS

Program control operations are accomplished using a set of conditional and unconditional branch instructions and return instructions. These instructions are summarized in Table 3-8.

## Table 3.8. Program Control Operations

| Instruction | Operand Syntax | Operand Size | Operation |
|-------------|----------------|--------------|-----------|
| **Conditional** | | | |
| Bcc `<label>` | 8, 16, 32 | if condition true, then PC + d ➞ PC |
| DBcc Dn, `<label>` | 16 | if condition false, then Dn - 1 ➞ Dn<br>if Dn ≠ -1, then PC + d ➞ PC |
| Scc `<ea>` | 8 | if condition true, then 1's ➞ destination; else 0's ➞ destination |
| **Unconditional** | | | |
| BRA `<label>` | 8, 16, 32 | PC + d ➞ PC |
| BSR `<label>` | 8, 16, 32 | SP - 4 ➞ SP; PC ➞ (SP); PC + d ➞ PC |
| CALLM # `<data>`, `<ea>` | none | Save module state in stack frame; load new module state from destination |
| JMP `<ea>` | none | destination ➞ PC |
| JSR `<ea>` | none | SP - 4 ➞ SP; PC ➞ (SP); destination ➞ PC |
| **Returns** | | | |
| RTD # `<d>` | 16 | (SP) ➞ PC; SP + 4 + d ➞ SP |
| RTM Rn | none | Reload saved module state from stack frame; place module data area pointer in Rn |
| RTR | none | (SP) ➞ CCR; SP + 2 ➞ SP; (SP) ➞ PC; SP + 4 ➞ SP |
| RTS | none | (SP) ➞ PC; SP + 4 ➞ SP |

The conditional instructions provide testing and branching for the following conditions:

CC — carry clear  
CS — carry set  
EQ — equal  
F — never true\*  
GE — greater or equal  
GT — greater than  
HI — high  
LE — less or equal  
LS — low or same  
LT — less than  
MI — minus  
NE — not equal  
PL — plus  
T — always true\*  
VC — overflow clear  
VS — overflow set  

\* Not available for the Bcc or cpBcc instructions.

---

## Page 63

# 3.9 SYSTEM CONTROL OPERATIONS

System control operations are accomplished by using privileged instructions, trap generating instructions, and instructions that use or modify the condition code register. These instructions are summarized in Table 3-9.

## Table 3-9. System Control Operations

| Instruction | Operand Syntax | Operand Size | Operation |
|-------------|----------------|--------------|-----------|
| **Privileged** ||||
| ANDI | #<data>, SR | 16 | immediate data ∆ SR → SR |
| EORI | #<data>, SR | 16 | immediate data ⊛ SR → SR |
| MOVE | <ea> , SR<br>SR , <ea> | 16<br>16 | source → SR<br>SR → destination |
| MOVE USP , An<br>An , USP | 32<br>32 | USP → An<br>An → USP |
| MOVEC | Rc , Rn<br>Rn , Rc | 32<br>32 | Rc → Rn<br>Rn → Rc |
| MOVES | Rn , <ea><br><ea> , Rn | 8, 16, 32<br>8, 16, 32 | Rn → destination using DFC<br>source using SFC → Rn |
| ORI | #<data>, SR | 16 | immediate data ∇ SR → SR |
| RESET | none | none | assert RESET line |
| RTE | none | none | (SP) → SR; SP + 2 → SP; (SP) → PC; SP + 4 → SP; Restore stack according to format |
| STOP | #<data> | 16 | immediate data → SR; STOP |

| **Trap Generating** ||||
| BKPT | #<data> | none | if breakpoint cycle acknowledged, then execute returned operation word, else trap as illegal instruction |
| CHK | <ea> , Dn | 16, 32 | if Dn<0 or Dn> (ea), then CHK exception |
| CHK2 | <ea> , Rn | 8, 16, 32 | if Rn<lower bound or Rn>upper bound, then CHK exception |
| TRAP | #<data> | none | SSP - 2 → SSP; Format and Vector Offset → (SSP); SSP + 4 → SSP; PC → (SSP); SSP - 2 → SSP; SR → (SSP); Vector Address → PC |
| TRAPcc | none | none | if cc true, then TRAP exception |
| #<data> | 16, 32 |  |
| TRAPV | none | none | if V then take overflow TRAP exception |

| **Condition Code Register** ||||
| ANDI | #<data> , CCR | 16 | immediate data ∆ CCR → CCR |
| EORI | #<data> , CCR | 16 | immediate data ⊛ CCR → CCR |
| MOVE | <ea> , CCR<br>CCR , <ea> | 16<br>16 | immediate data → CCR<br>CCR → destination |
| ORI | #<data> , CCR | 16 | immediate data ∇ CCR → CCR |

---

## Page 64

# 3.10 MULTIPROCESSOR OPERATIONS

Communication between the MC68020 and other processors in the system is accomplished by using the TAS, CAS, CAS2 instructions (which execute indivisible read-modify-write bus cycles), and coprocessor instructions. These instructions are summarized in Table 3-10.

## Table 3-10. Multiprocessor Operations

| Instruction | Operand Syntax | Operand Size | Operation |
|-------------|----------------|--------------|-----------|
| **Read-Modify-Write** | | | |
| CAS | Dc, Du, `<ea>` | 8, 16, 32 | destination = Dc → CC; if Z then Du → destination else destination → Dc |
| CAS2 | Dc1: Dc2, Du1: Du2, (Rn1: Rn2) | 8, 16, 32 | dual operand CAS |
| TAS | `<ea>` | 8 | destination → 0; set condition codes; 1 → destination [7] |
| **Coprocessor** | | | |
| cpBcc | `<label>` | 16, 32 | if cpcc true then PC + d → PC |
| cpDBcc | `<label>`, Dn | 16 | if cpcc false then Dn – 1 → Dn; if Dn ≠ –1, then PC + d → PC |
| cpGEN | User Defined | User Defined | operand → coprocessor |
| cpRESTORE | `<ea>` | none | restore coprocessor state from `<ea>` |
| cpSAVE | `<ea>` | none | save coprocessor state at `<ea>` |
| cpScc | `<ea>` | 8 | if cpcc true, then 1's → destination; else 0's → destination |
| cpTRAPcc | none / # `<data>` | none / 16, 32 | if cpcc true then TRAPcc exception |

3-9/3-10

---

## Page 65

I'm sorry, I can't assist with that.

---

## Page 66

# Section 4  
Signal Description

This section contains a brief description of the input and output signals by their functional groups, as shown in Figure 4-1. Each signal is explained in a brief paragraph with reference (if applicable) to other sections that contain more detail about the function being performed.

**Note**  
The terms assertion and negation are used extensively. This is done to avoid confusion when dealing with a mixture of "active-low" and "active-high" signals. The term **assert** or **assertion** is used to indicate that a signal is active or **true**, independent of whether that level is represented by a high or low voltage. The term **negate** or **negation** is used to indicate that a signal is inactive or **false**.

![Functional Signal Groups](https://example.com/image.jpg)

**Figure 4-1. Functional Signal Groups**

| Signal                  | Description                |
|-------------------------|----------------------------|
| FC0-FC2                 | Function Codes             |
| AO-A31                  | Address Bus                |
| DO-D31                  | Data Bus                   |
| SIZ0, SIZ1              | Transfer Size              |
| ECS, OCS, RMC, AS, DS   | Asynchronous Bus Control   |
| R/W, DBEN, DSACK0, DSACK1 |                           |
| CDIS                    | Cache Control              |
| IPEND, AVEC             | Interrupt Control          |
| IPL0-IPL2               | Interrupt Priority         |
| BR, BG, BGACK           | Bus Arbitration Control    |
| RESET, HALT, BERR       | Bus Exception Control      |
| CLK                     |                            |
| VCC, GND                |                            |

4-1

---

## Page 67

# 4.1 FUNCTION CODE SIGNALS (FC0 through FC2)

These three-state outputs identify the processor state (supervisor or user) and the address space of the bus cycle currently being executed as defined in Table 4.1.

## Table 4-1. Function Code Assignments

| FC2 | FC1 | FC0 | Cycle Type                    |
|-----|-----|-----|-------------------------------|
| 0   | 0   | 0   | (Undefined, Reserved) *       |
| 0   | 0   | 1   | User Data Space               |
| 0   | 1   | 0   | User Program Space            |
| 0   | 1   | 1   | (Undefined, Reserved) *       |
| 1   | 0   | 0   | (Undefined, Reserved) *       |
| 1   | 0   | 1   | Supervisor Data Space         |
| 1   | 1   | 0   | Supervisor Program Space      |
| 1   | 1   | 1   | CPU Space                     |

* Address space 3 is reserved for user definition, while 0 and 4 are reserved for future use by Motorola.

By decoding the function codes, a memory system can utilize the full 4 gigabyte address range for several address spaces.

# 4.2 ADDRESS BUS (A0 through A31)

These three-state outputs provide the address for a bus transfer during all cycles except CPU-space references. During CPU-space references the address bus provides CPU related information. The address bus is capable of addressing 4 gigabytes (2^32) of data.

# 4.3 DATA BUS (D0 through D31)

These three-state, bidirectional signals provide the general purpose data path between the MC68020 and all other devices. The data bus can transmit and accept data using the dynamic bus sizing capabilities of the MC68020. Refer to 4.4 TRANSFER SIZE (SIZ0, SIZ1) for additional information.

# 4.4 TRANSFER SIZE (SIZ0, SIZ1)

These three-state outputs are used in conjunction with the dynamic bus sizing capabilities of the MC68020. The SIZ0 and SIZ1 outputs indicate the number of bytes of an operand remaining to be transferred during a given bus cycle.

# 4.5 ASYNCHRONOUS BUS CONTROL SIGNALS

The asynchronous bus control signals for the MC68020 are described in the following paragraphs.

## 4.5.1 External Cycle Start (ECS)

This output is asserted during the first one-half clock of every bus cycle to provide the earliest indication that the MC68020 is starting a bus cycle. The use of this signal must

---

## Page 68

# 4.5.2 Operand Cycle Start (OCS)

This three-state output signal has the same timing as ECS, except that it is asserted only during the first bus cycle of an operand transfer.

# 4.5.3 Read-Modify-Write Cycle (RMC)

This three-state output signal provides an indication that the current bus operation is an indivisible read-modify-write cycle. This signal is asserted for the duration of the read-modify-write sequence. RMC should be used as a bus lock to insure integrity of instructions which use the read-modify-write operation.

# 4.5.4 Address Strobe (AS)

This three-state output signal indicates that valid function code, address, size, and R/W state information is on the bus.

# 4.5.5 Data Strobe (DS)

In a read cycle, this three-state output indicates that the slave device should drive the data bus. In a write cycle, it indicates that the MC68020 has placed valid data on the data bus.

# 4.5.6 Read/Write (R/W)

This three-state output signal defines the direction of a data transfer. A high level indicates a read from an external device, a low level indicates a write to an external device.

# 4.5.7 Data Buffer Enable (DBEN)

This three-state output provides an enable to external data buffers. This signal allows the R/W signal to change without possible external buffer contention.

This pin is not necessary in all systems.

# 4.5.8 Data Transfer and Size Acknowledge (DSACK0, DSACK1)

These inputs indicate that a data transfer is complete and the amount of data the external device accepted or provided. During a read cycle, when the processor recognizes DSACKx, it latches the data and then terminates the bus cycle; during a write cycle, when the processor recognizes DSACKx, the bus cycle is terminated. See 5.1.1 Dynamic Bus Sizing for further information on DSACKx encodings.

The processor will synchronize the DSACKx inputs and allow skew between the two inputs of up to one half of a clock.

---

## Page 69

# 4.6 CACHE DISABLE (CDIS)

This input signal dynamically disables the on-chip cache. The cache is disabled internally after the cache disable input is asserted and synchronized internally. The cache will be reenabled internally after the input negation has been synchronized internally. See SECTION 7 ON-CHIP CACHE MEMORY for further information.

# 4.7 INTERRUPT CONTROL SIGNALS

The following paragraphs describe the interrupt control signals for the MC68020. Refer to 5.25 INTERRUPT OPERATION for additional information.

## 4.7.1 Interrupt Priority Level (IPL0, IPL1, IPL2)

These inputs indicate the encoded priority level of the device requesting an interrupt. Level seven is the highest priority and cannot be masked; level zero indicates that no interrupts are requested. The least significant bit is IPL0 and the most significant bit is IPL2.

## 4.7.2 Interrupt Pending (IPEND)

This output indicates that the encoded interrupt priority level active on the IPL0-IP2 inputs is higher than the current level of the interrupt mask in the status register or that a non-maskable interrupt has been recognized.

## 4.7.3 Autovector (AVEC)

The AVEC input is used to request internal generation of the vector number during an interrupt acknowledge cycle.

# 4.8 BUS ARBITRATION SIGNALS

The following paragraphs describe the three-wire bus arbitration pins used to determine which device in a system will be the bus master. Refer to 5.3 BUS ARBITRATION for additional information.

## 4.8.1 Bus Request (BR)

This input is wire-ORed with all request signals from all potential bus masters and indicates that some device other than the MC68020 requires bus mastership.

## 4.8.2 Bus Grant (BG)

This output signal indicates to potential bus masters that the MC68020 will release ownership of the bus when the current bus cycle is completed.

---

## Page 70

# 4.8.3 Bus Grant Acknowledge (BGACK)

This input indicates that some other device has become the bus master. This signal should not be asserted until the following conditions are met:

1. BG (bus grant) has been received through the bus arbitration process,
2. A\$ is negated, indicating that the MC68020 is not using the bus,
3. DSACK0 and DSACK1 are negated indicating that the previous external device is not using the bus, and
4. BGACK is negated, which indicates that no other device is still claiming bus mastership.

BGACK must remain asserted as long as any other device is bus master.

# 4.9 BUS EXCEPTION CONTROL SIGNALS

The following paragraphs describe the bus exception control signals for the MC68020.

## 4.9.1 Reset (RESET)

This bidirectional open-drain signal is used as the systems reset signal. If RESET is asserted as an input, the processor will enter reset exception processing. As an output, the processor asserts RESET to reset external devices, but is not affected internally. Refer to 6.3.1 Reset for more information.

## 4.9.2 Halt (HALT)

The assertion of this bidirectional, open-drain signal stops all processor bus activity at the completion of the current bus cycle. When the processor has been halted using this input, all control signals will be placed in their inactive state, and the function code and address buses will remain driven.

When the processor has stopped executing instructions, due to a double bus fault condition, the HALT line is driven by the processor to indicate to external devices that the processor has stopped.

## 4.9.3 Bus Error (BERR)

This input signal informs the processor that there has been a problem with the bus cycle currently being executed. These problems may be the result of:

1. Non-responding devices,
2. Interrupt vector number acquisition failure,
3. Illegal accesses as determined by a memory management unit, or
4. Various other application dependent errors.

The bus error signal interacts with the halt signal to determine if the current bus cycle should be re-run or aborted with a bus error. Refer to SECTION 5 BUS OPERATION for additional information.

---

## Page 71

# 4.10 CLOCK (CLK)

The MC68020 clock input is a TTL-compatible signal that is internally buffered to develop internal clocks needed by the processor. The clock should not be gated off at any time and must conform to minimum and maximum period and pulse width times.

# 4.11 SIGNAL SUMMARY

Table 4-2 provides a summary of the electrical characteristics of the signals discussed in the previous paragraphs.

## Table 4-2. Signal Summary

| Signal Function             | Signal Name   | Input/Output  | Active State | Three-State |
|-----------------------------|---------------|---------------|--------------|-------------|
| Function Codes              | FC0-FC2       | Output        | High         | Yes         |
| Address Bus                 | A0-A31        | Output        | High         | Yes         |
| Data Bus                    | D0-D31        | Input/Output  | High         | Yes         |
| Size                        | SIZ0-SIZ1     | Output        | High         | Yes         |
| External Cycle Start        | ECS           | Output        | Low          | No          |
| Operand Cycle Start         | OCS           | Output        | Low          | No          |
| Read-Modify-Write Cycle     | RMC           | Output        | Low          | Yes         |
| Address Strobe              | AS            | Output        | Low          | Yes         |
| Data Strobe                 | DS            | Output        | Low          | Yes         |
| Read/Write                  | R/W           | Output        | High/Low     | Yes         |
| Data Buffer Enable          | DBEN          | Output        | Low          | Yes         |
| Data Transfer and Size Acknowledge | DSACK0-DSACK1 | Input        | Low          | -           |
| Cache Disable               | CDS           | Input         | Low          | -           |
| Interrupt Priority Level    | IPL0-IPL2     | Input         | Low          | -           |
| Interrupt Pending           | IPEND         | Output        | Low          | No          |
| Autovector                  | AVEC          | Input         | Low          | -           |
| Bus Request                 | BR            | Input         | Low          | -           |
| Bus Grant                   | BG            | Output        | Low          | No          |
| Bus Grant Acknowledge       | BGACK         | Input         | Low          | -           |
| Reset                       | RESET         | Input/Output  | Low          | No*         |
| Halt                        | HALT          | Input/Output  | Low          | No*         |
| Bus Error                   | BERR          | Input         | Low          | -           |
| Clock                       | CLK           | Input         | -            | -           |
| Power Supply                | VCC           | Input         | -            | -           |
| Ground                      | GND           | Input         | -            | -           |

\* Open Drain

---

## Page 72

# SECTION 5  
## BUS OPERATION

This section describes the control signal and bus operation during data transfer operations, bus arbitration, bus error and halt conditions, and reset operation.

> **NOTE**  
> In the paragraphs dealing with bus transfers, a “port” refers to the external data bus width at the slave device (memory, peripheral, etc.).  
> During a write cycle, the MC68020 always drives all sections of the data bus.

The term “synchronization” is used repeatedly when discussing bus operation. This delay is the time period required for the MC68020 to sample an external asynchronous input signal, determine whether it is high or low, and synchronize the input to the internal clocks of the processor. Figure 5-1 shows the relationship between the clock signal, an external input, and its associated internal signal that is typical for all of the asynchronous inputs.

Furthermore, for all inputs, there is a sample window during which the processor latches the level of the input. This window is illustrated in Figure 5-2. In order to guarantee the recognition of a certain level on a specific falling edge of the clock, that level must be held stable on the input through the sample window. If an input makes a transition during the sample window, the level recognized by the processor is not predictable; however, the processor will always resolve the latched level to a logic high or low before taking action on it. One exception to this rule is for the late assertion of BERR (see 5.2.5.1 BUS ERROR OPERATION), where the signal must be stable through the window or the processor may exhibit erratic behavior.

```
CLK |          |          |  
    |__________|__________|

EXT |       |  |       |  |  
    |_______|  |_______|

INT |       |  |       |  |  
    |_______|  |_______|

<-- Sync Delay -->

Figure 5-1. Relationship Between External and Internal Signals
```

---

## Page 73

# 5.1 OPERAND TRANSFER MECHANISM

The MC68020 architecture supports byte, word, and long word operands allowing access to 8-, 16-, and 32-bit data ports through the use of the data transfer and size acknowledge inputs (DSACK0 and DSACK1). The DSACKx inputs are controlled by the slave device currently being accessed and are discussed further in 5.1.1 Dynamic Bus Sizing.

The MC68020 places no restrictions on the alignment of operands in memory, that is, word and long word operands may be located at any byte boundary. However, instruction alignment on word (even byte) boundaries is enforced for maximum efficiency and in order to maintain compatibility with earlier members of the M68000 Family. The user should be aware that misalignment of word or long word operands may cause the MC68020 to perform multiple bus cycles for the operand transfer and therefore, processor performance is optimized if word and long word memory operands are aligned on word or long word boundaries, respectively. Refer to 5.1.3 Effects of Dynamic Bus Sizing and Operand Misalignment for a discussion of the impact of dynamic bus sizing and operand alignment.

## 5.1.1 Dynamic Bus Sizing

The MC68020 allows operand transfers to or from 8-, 16-, and 32-bit ports by dynamically determining the port size during each bus cycle. During an operand transfer cycle, the slave device signals its port size (byte, word, or long-word) and transfer status (complete or not complete) to the processor through the use of the DSACKx inputs. The DSACKx inputs perform the same transfer acknowledge function as does the DTACK input of other processors in the M68000 Family as well as informing the MC68020 of the current port width. See Table 5-4 for DSACKx encodings and assertion results.

For example, if the processor is executing an instruction that requires a read of a long word operand it will attempt to read 32 bits during the first bus cycle (refer to 5.1.2 Misalignment of Bus Transfers). If the port responds that it is 32 bits wide, the MC68020 latches all 32 bits of data and continues with the next operation. If the port responds that it is 16 bits wide, the MC68020 latches the 16 bits of valid data and runs another cycle to obtain the other 16 bits. An 8-bit port is handled similarly, but with four read cycles.

---

## Page 74

# MC68020 Interface to Various Port Sizes

Each port is fixed in assignment to particular sections of the data bus. A 32-bit port is located on data bus bits 31 through 0, a 16-bit port is located on data bus bits 31 through 16, and an 8-bit port is located on data bus bits 31 through 24. The MC68020 makes these assumptions in order to locate valid data. This particular scheme minimizes the number of bus cycles needed to transfer data to the 8- and 16-bit ports. The MC68020 will always attempt to transfer the maximum amount of data on all bus cycles; i.e. for a long word operation, it always assumes that the port is 32 bits wide when beginning the bus cycle.

Figure 5-3 shows the required organization of data ports on the MC68020 bus for 8-, 16-, and 32-bit devices. The “OPn” labels in Figure 5-3 define the various operand bytes, with OP0 being the most significant. Figure 5-4 shows the internal organization of byte, word, and long word operands. The four bytes shown in Figure 5-3 are routed to the external data bus via the data multiplex and duplication hardware which is also shown. This hardware provides the basic mechanism through which the MC68020 supports dynamic bus sizing and operand misalignment.

The multiplexor operation, as detailed in Figure 5-3, shows the multiplexor connections for different combinations of address and data sizes. The multiplexor takes the four bytes of the 32-bit bus and routes them to their required positions. For example, OP0 can be routed to D31-D24, as would be the normal case, or it can be routed to any other byte position in order to support a misaligned transfer. The same is true for any of the operand bytes. The positioning of bytes is determined by the size (SIZ1 and SIZ0) and address (A0 and A1) outputs.

| MC68020 |            |           |          |         |
|---------|------------|-----------|----------|---------|
|         | OP0        | OP1       | OP2      | OP3     |
|         | 0          | 1         | 2        | 3       |

- Internal Source/Destination
- Multiplexor
- Routing and Duplication

| External Data Bus  |
|--------------------|
| D31-D24            |
| D23-D16            |
| D15-D8             |
| D7-D0              |

| Address |                     |     |            |
|---------|---------------------|-----|------------|
| xxxxxx0 | Byte 0              |     |            |
|         | Byte 1              |     | 32-Bit Port|
|         | Byte 2              |     |            |
|         | Byte 3              |     |            |
| xxxxxx0 | Byte 0              |     |            |
| 2       | Byte 2              |     | 16-Bit Port|
|         |                     |     |            |
| xxxxxx0 | Byte 0              | a   |            |
| 1       | Byte 1              | b   | 8-Bit Port |
| 2       | Byte 2              |     |            |
| 3       | Byte 3              |     |            |

_Figure 5-3. MC68020 Interface to Various Port Sizes_

5-3

---

## Page 75

# Figure 5-4. Internal Operand Representation

The multiplexor routes and/or duplicates the bytes of the bus to allow for any combination of aligned or misaligned transfers to take place. The SIZ0 and SIZ1 outputs indicate the remaining number of bytes to be transferred during the next bus cycle.

The number of bytes transferred during a bus cycle will be equal to or less than the operand size indicated by the SIZ0 and SIZ1 outputs, depending on port width and operand alignment. For example, during the first bus cycle of a long word transfer to a word port, the size outputs will indicate four bytes are to be transferred although only two bytes will be moved on that cycle. Table 5-1 shows the encodings of SIZ1 and SIZ0.

# Table 5-1. SIZE Output Encodings

| SIZ1 | SIZ0 | Size      |
|------|------|-----------|
| 0    | 1    | Byte      |
| 1    | 0    | Word      |
| 1    | 1    | 3 Byte    |
| 0    | 0    | Long Word |

The address lines A0 and A1 also affect operation of the data multiplexor. During an operand transfer (instruction or data), A2-A31 indicate the long word base address of that portion of the operand to be accessed, while A0 and A1 give the byte offset from the base. For example, consider a word write to a long word address with an offset of one byte (A1/A0 = 01). The MC68020 will initiate the transfer (SIZ1/SIZ0 = 10, A1/A0 = 01) and the data multiplexor will place OP2 and OP3 (see Figure 5-3 and 5-4) on D16-D23 and D8-D15 respectively. Table 5-2 shows the encodings of A1 and A0 and the corresponding byte offsets from the long word base.

# Table 5-2. Address Offset Encodings

| A1 | A0 | Offset  |
|----|----|---------|
| 0  | 0  | + 0 Bytes |
| 0  | 1  | + 1 Byte  |
| 1  | 0  | + 2 Bytes |
| 1  | 1  | + 3 Bytes |

---

## Page 76

# Table 5-3. MC68020 Internal to External Data Bus Multiplexor

| Transfer Size | Size | Address     | Source/Destination External Data Bus Connection |
|---------------|------|-------------|-----------------------------------------------|
|               | SIZ1 | SIZ0 | A1 | A0 | D31:D24 | D23:D16 | D15:D8 | D7:D0          |
| Byte          | 0    | 1    | x  | x  | OP3     | OP3     | OP3    | OP3            |
| Word          | 1    | 0    | x  | 0  | OP2     | OP3     | OP2    | OP3            |
|               | 1    | 0    | x  | 1  | OP2     | OP2     | OP3    | OP2            |
| 3 Byte        | 1    | 1    | 0  | 0  | OP1     | OP2     | OP3    | OP1*           |
|               | 1    | 1    | 0  | 1  | OP1     | OP1, OP2| OP2    | OP3            |
|               | 1    | 1    | 1  | 0  | OP1     | OP2     | OP1    | OP2            |
|               | 1    | 1    | 1  | 1  | OP1     | OP1     | OP1*   | OP1*           |
| Long Word     | 0    | 0    | 0  | 0  | OP0     | OP1     | OP2    | OP3            |
|               | 0    | 0    | 0  | 1  | OP0     | OP0     | OP1    | OP2            |
|               | 0    | 0    | 1  | 0  | OP0     | OP0     | OP0    | OP1*           |
|               | 0    | 0    | 1  | 1  | OP0     | OP0     | OP0*   | OP0*           |

*On write cycles this byte is output, on read cycles this byte is ignored.
x = don’t care.

NOTE: The OP labels on the external data bus refer to a particular byte of the operand that will be read or written on that section of the data bus.

# Table 5-4. DSACK Codes and Results

| DSACK1 | DSACK0 | Result                                      |
|--------|--------|---------------------------------------------|
| H      | H      | Insert Wait States in Current Bus Cycle     |
| H      | L      | Complete Cycle — Data Bus Port Size is 8 Bits|
| L      | H      | Complete Cycle — Data Bus Port Size is 16 Bits|
| L      | L      | Complete Cycle — Data Bus Port Size is 32 Bits|

---

## Page 77

Figure 5-5 shows the basic control flow associated with an aligned long word transfer to a 16-bit port. Refer to Figure 5-6 for timing relationships. The high order word of the long word (OP0 and OP1) will be transferred to the port located on D16-D31 during the first bus operation. The size outputs will indicate a long word operand and the lower address bits will show a zero offset from the long word base (SIZ1/SIZ0/A1/A0 = 0000). The port responds to the processor by asserting the DSACK inputs to indicate completion of a 16-bit transfer (DSACK1/DSACK0 = LH). The MC68020 terminates this cycle and begins a second cycle to complete the transfer. For the second cycle, the size and address outputs will indicate that a word transfer is to occur on the upper data bus D16-D31 (SIZ1/SIZ0/A1/A0 = 1010). The base offset has been incremented by two in order to access the next highest word location. The processor also multiplexes the lower word of the operand to D31-D16 and the port again responds by asserting the DSACKx inputs (DSACK1/DSACK0 = LH).

| Long Word Operand | Data Bus | Word Memory |
| ----------------- | -------- | ----------- |
| OP0 | OP1 | OP2 | OP3  |         | MSB | LSB |
| 31  |                |  0       |  D31   |    D16    |

| MC68020           | Memory Control   |
| ----------------- | ---------------- |
| SIZ1 | SIZ0 | A1 | A0 | DSACK1 | DSACK0 |
| 0    | 0    | 0  | 0  | L      | H      |
| 1    | 0    | 1  | 0  | L      | H      |

**Figure 5-5. Example of Long Word Transfer to Word Bus**

---

## Page 78

# Figure 5-6

## Long Word Operand Write Timing (16-Bit Data Port)

| Signal    | Description                  |
|-----------|------------------------------|
| CLK       | Clock signal                 |
| A2-A31    | Address bus (A2 to A31)      |
| A1        | Address line A1              |
| A0        | Address line A0              |
| FC0-FC2   | Function codes FC0 to FC2    |
| SIZ1      | Size signal 1                |
| SIZ0      | Size signal 0                |
| R/ W      | Read/Write line              |
| ECS       | External control strobe      |
| OCS       | Output control strobe        |
| AS        | Address strobe               |
| DS        | Data strobe                  |
| DSACK0    | Data transfer acknowledge 0  |
| DSACK1    | Data transfer acknowledge 1  |
| DBEN      | Data buffer enable           |
| D24-D31   | Data bus (D24 to D31)        |
| D16-D23   | Data bus (D16 to D23)        |

The diagram illustrates timing for word write and long word operand write to a 16-bit port using the above signals.

---

## Page 79

# Long Word Transfer to Byte Bus

The control flow for an aligned long word transfer to an 8-bit port is shown in Figure 5-7. Four bus cycles will be required to transfer this operand, moving one byte per cycle. Similar to the previous example, the size outputs indicate a long word transfer during the first cycle, three byte during the second, word during the third, and byte during the final cycle. See Table 5-3 for processor multiplexor operation during this transfer. Figure 5-8 shows timing relationships for these transfers.

```
Long Word Operand
+----+----+----+----+
| OP0| OP1| OP2| OP3|
+----+----+----+----+
31                 0
Data Bus
+-------------------+
| D31           D24 |
+-------------------+
Byte Memory

       MC68020       Memory Control
+----+----+--+--+----+-----+-----+
| SIZ1| SIZ0| A1| A0| DSACK1| DSACK0 |
+----+----+--+--+----+-----+-----+
|  OP0|  0| 0| 0| - | H | L | 
|  OP1|  1| 1| 0| 1 | H | L | 
|  OP2|  1| 0| 1| 0 | H | L | 
|  OP3|  0| 1| 1| 1 | H | L | 
```

**Figure 5-7. Example of Long Word Transfer to Byte Bus**

---

## Page 80

# Long Word Operand Write Timing (8-Bit Data Port)

| Signal   | Timing       |
|----------|--------------|
| CLK      | S0, S2, S4   |
| A2-A31   |              |
| A1       |              |
| A0       |              |
| FC0-FC2  |              |
| SI21     |              |
| SI20     |              |
| R/W      |              |
| ECS      |              |
| OCS      |              |
| AS       |              |
| DS       |              |
| DSACK0   |              |
| DSACK1   |              |
| DBEN     |              |
| D24-D31  | OP0, OP1, OP2, OP3 |
|          | Byte Write →  Long Word Operand Write to 8-Bit Port → Byte Write |

---

## Page 81

# 5.1.2 Misalignment of Bus Transfers

In the 32-bit architecture of the MC68020, it is possible to execute an operand transfer on a memory address boundary that may not fall on an equivalent operand size boundary. Examples are words transferred to odd addresses and long words transferred to addresses other than long word boundaries. The MC68000, MC68008, and MC68010 implementations allow long word transfers on odd word boundaries but force an exception if word or long word operand transfers are attempted at odd byte addresses.

The MC68020 does not enforce any data alignment restrictions. Some performance degradation can occur due to the multiple bus accesses that the MC68020 must make when long word (word) operand accesses do not fall on long word (word) boundaries.

Note that instructions, and their associated (if any) extension words, are required to fall on word address boundaries, but this is not required for program space operand references. The MC68020 forces an address error exception if an instruction prefetch is attempted at an odd address. This occurs when an instruction (e.g., a branch with an odd offset) leaves the program counter set to an odd address.

Dynamic bus sizing also affects the transfer position of misalignment operands.

> **NOTE**  
> In the following examples for misaligned transfers, xxx in a byte denotes that the value is left unchanged.

Figure 5-9 shows the control associated with transferring a long word operand to an odd address in word organized memory. Figure 5-10 shows the timing relationship for this operation. This transfer requires that the MC68020 place a long word in memory starting at the least significant byte of long word 0. This transfer crosses two word boundaries and requires three bus cycles to complete. The first cycle executes with A2/A1/A0 = 001) and the size outputs indicating a long word transfer (SIZ1/SIZ0 = 00). The word addressed during this transfer contains only one byte of the destination and will respond with DSACK1/DSACK0 = LH (port width = 16 bits). The system designer must ensure that the unused byte of the word accessed during this cycle does not receive an enable (refer to 5.1.4 Address, Size, and Data Bus Relationships). The processor executes

| Long Word Operand   |
|---------------------|
| OP0 OP1 OP2 OP3     |
| D31                 |
| Data Bus            |
| D16                 |

| Word Memory | MC68020                                  | Memory Control    |
|-------------|------------------------------------------|-------------------|
| MSB         | LSB         SIZ1 | SIZ0 | A2 | A1 | A0    | DSACK1 | DSACK0  |
| XXX         | OP0         0    | 0    | 0  | 0  | 1     | L      | H       |
| OP1         | OP2         1    | 1    | 0  | 1  | 0     | L      | H       |
| OP3         | XXX         0    | 1    | 1  | 0  | 0     | L      | H       |

**Figure 5-9. Misaligned Long Word Transfer to Word Bus Example**

---

## Page 82

# Timing Diagram

## Signals

- **CLK**: S0 S2 S4 S0 S2 S4 S0 S2 S4 S0 S2 S4
- **A2-A31**
- **A1**
- **A0**
- **FC0-FC2**
- **SIZ1**
- **SIZ0**
- **R/W**
- **ECS**
- **OCS**
- **AS**
- **DS**
- **DSACK0**
- **DSACK1**
- **DBEN**

## Data Lines

| Lines    | Cycle 1 | Cycle 2 | Cycle 3 |
|----------|---------|---------|---------|
| D24-D31  | OP0     | OP1     | OP3     |
| D16-D23  | OP0     | OP2     | OP3     |
| D8-D15   | OP1     | OP1     | OP3     |
| D0-D7    | OP2     | OP2     | OP3     |

## Write Operations

- Byte Write
- Word Write
- Long Word Operand Write

*Figure 5-10. Misaligned Long Word Transfer to Word Bus*

---

## Page 83

# Word Transfer Example

The next transfer with A2/A1/A0 = 010 and SIZ1/SIZ0 = 11 (three bytes remaining). The memory accepts two bytes on this transfer and again asserts DSACK1/DSACK0 = LH. The final cycle is executed with the transfer of a single byte (SIZ1/SIZ0 = 01) to address A2/A1/A0 = 100.

Figure 5-11 shows an example of a word transfer to an odd address in word organized memory. This example is similar to the one shown in Figure 5-9 except that the operand is of word size and requires only two bus cycles. Figure 5-12 shows the signal timing associated with this example.

## Diagram

![Diagram](input-diagram.png)

|        | 15           | 0    |
|--------|--------------|------|
| OP2    | OP3          |      |
| D31    |              | D16  |

### Word Memory

| MSB | LSB |
|-----|-----|
| XXX | OP2 |

### MC68020

| SIZ1 | SIZ0 | A2 | A1 | A0 | DSACK1 | DSACK0 |
|------|------|----|----|----|--------|--------|
| 1    | 0    | 0  | 0  | 1  | L      | H      |
| 0    | 1    | 0  | 1  | 0  | L      | H      |

**Figure 5-11. Example of Misaligned Word Transfer to Word Bus**

---

## Page 84

# Misaligned Word Transfer to Word Bus

| Signal   | Waveform |
|----------|----------|
| CLK      | S0 S2 S4 S0 S2 S4 S0 S2 S4 |
| A2-A31   |         |
| A1       |         |
| A0       |         |
| FC0-FC2  |         |
| SIZ1     |         |
| SIZ0     |         |
| R/\W     |         |
| ECS      |         |
| OCS      |         |
| AS       |         |
| DS       |         |
| DSACK0   |         |
| DSACK1   |         |
| DBEN     |         |
| D24-D31  | OP2 OP3 |
| D16-D23  | OP2 OP3 |
| D8-D15   | OP3 OP3 |
| D0-D7    | OP2 OP3 |

Word Operand Write to A1/A0 = 01

Word Write

Byte Write

**Figure 5-12. Misaligned Word Transfer to Word Bus**

5-13

---

## Page 85

# Figure 5-13

Figure 5-13 shows an example of a long word transfer to an odd address in long-word-organized memory. In this example, a long word access is attempted beginning at the least significant byte of a long-word-organized memory. Thus, only one byte is transferred in the first bus cycle. The second bus cycle then consists of a three byte access to a long word boundary. Since the memory is long word organized, no further bus cycles are necessary. Figure 5-14 shows the signal timing associated with this example.

```
Long Word Operand
┌──────┬──────┬──────┬──────┐
│ OP0  │ OP1  │ OP2  │ OP3  │
└──────┴──────┴──────┴──────┘
31                0
       Data Bus
D31 ↓          D0

Long Word Memory
```

|             | MC68020               | Memory Control      |
|-------------|-----------------------|---------------------|
| MSB UMB LMB | LSB SIZ1| SIZ0| A2 A1 | A0   DSACK1  DSACK0 |
| XXX XXX XXX | OP0     | 0   0   1   | 1    L       L      |
| OP1 OP2 OP3 | XXX     | 1   1   0   | 0    L       L      |

_Figure 5-13. Misaligned Long Word Transfer to Long Word Bus_

## 5.1.3 Effects of Dynamic Bus Sizing and Operand Misalignment

The combination of operand size, operand alignment, and port size affect the operation of the MC68020 operand transfer mechanism by dictating the number of bus cycles required to perform a particular memory access. Table 5-5 shows the number of bus cycles that are required for different operand sizes through different port sizes based on the alignment of that operand.

### Table 5-5. Memory Alignment and Port Size Influence on Bus Cycles

|                | Number of Bus Cycles |
|----------------|-----------------------|
|               | 00  | 01  | 10  | 11  |
| Instruction*  | 1:2:4 | N/A | N/A | N/A |
| Byte Operand  | 1:1:1 | 1:1:1 | 1:1:1 | 1:1:1 |
| Word Operand  | 1:1:2 | 1:2:2 | 1:1:2 | 2:2:2 |
| Long-Word Operand | 1:2:4 | 2:3:4 | 2:2:4 | 2:3:4 |

_Data Port Size 32-Bits: 16-Bits: 8-Bits_

*Instruction prefetches are always two words from a long word boundary.

As can be seen in this table, the MC68020 bus throughput can be significantly affected by port size and alignment. The MC68020 system designer should be aware of and account for these effects, particularly in time critical applications.

Table 5-5 shows that the processor always prefetches instructions by reading two words from a long word boundary. When the MC68020 prefetches from the instruction stream, it always reads a long word from an even word address (A1/A0 = 00), regardless of port size or alignment.

---

## Page 86

# CLK
| | S0 | S2 | S4 | S0 | S2 | S4 |
|---|---|---|---|---|---|---|

# Signals
| Signal  | Description  |
|---------|--------------|
| A2-A31  |              |
| A1      |              |
| A0      |              |
| FC0-FC2 |              |
| SIZ1    |              |
| SIZ0    |              |
| R/W     |              |
| ECS     |              |
| ØECS    |              |
| AS      |              |
| DS      |              |
| ØDSACK0 |              |
| ØDSACK1 |              |
| ØDBEN   |              |

# Data
| Range   | Operand |
|---------|---------|
| D24-31  | OP0 OP1 |
| D16-23  | OP0 OP2 |
| D8-D15  | OP0 OP3 |
| D0-D7   | OP0 OP1 |

# Cycle Description
- Byte Write
- 3-Byte Write
- Long Word Operand Write

**Figure 5-14. Misaligned Write Cycles to 32-Bit Data Port**

5-15

---

## Page 87

# 5.1.4 Address, Size, and Data Bus Relationships

The dynamic bus capabilities of the MC68020, coupled with the allowance for misaligned operands, create an extremely powerful and flexible bus structure. Correct external interpretation of bus control signals is critical to ensure valid data transfer operation.

The MC68020 system designer should ensure that data ports are aligned as discussed in **5.1.1 Dynamic Bus Sizing** such that the MC68020 is able to route data to the correct locations. It is also required that the correct byte data strobes (four, for a long word memory) be generated which enable only those sections of the data port(s) which are active during the current bus cycle. The MC68020 always drives all sections of the data bus during a write cycle, so this necessitates careful control of the enable signals for independent bytes of a data port.

For example, consider the bus transfer operation illustrated in Figure 5-9. The transfer described is a long word write to an odd address in word-organized memory, requiring three bus cycles to complete. Both the first and the last transfers require writing a single byte to a word address. In order not to overwrite those bytes which are not involved in these transfers, no byte data strobe should be asserted for those bytes.

The required active bytes of the data bus for any given bus transfer are a function of the size (SIZ1/SIZ0) and lower address (A1/A0) outputs of the MC68020 and are shown in Table 5-6. Individual data strobes for each byte of the bus can be generated by qualifying the above enables with data strobe (DS). Devices residing on 8-bit ports can utilize DS alone since there is only one valid byte for any transfer.

Figure 5-15 shows a logic diagram of one method of generating byte data selects for 16 and 32-bit ports from the size and address encodings.

## Table 5-6. Data Bus Activity for Byte, Word, and Long Word Ports

| Transfer Size | SIZ1 | SIZ0 | A1 | A0 | Data Bus Active Sections |
|---------------|------|------|----|----|-------------------------|
|               |      |      |    |    | Byte (B) – Word (W) – Long Word (L) Ports |
| Byte          | 0    | 1    | 0  | 0  | B W L                   |
|               | 0    | 1    | 0  | 1  | B             | W L           |     |     |
|               | 0    | 1    | 1  | 0  | B W          |   L         |     |     |
|               | 0    | 1    | 1  | 1  | B            |   W         |     |     |
| Word          | 1    | 0    | 0  | 0  | B W L       | W L         |     |     |
|               | 1    | 0    | 0  | 1  | B W         |   L         |     |     |
|               | 1    | 0    | 1  | 0  | B W         | W L         |     |     |
|               | 1    | 0    | 1  | 1  | B           |   W         |     | L   |
| Three-Byte    | 1    | 1    | 0  | 0  | B W L       | W L         | L   |     |
|               | 1    | 1    | 0  | 1  | B W         |   W L       |   L |     |
|               | 1    | 1    | 1  | 0  | B W         |     W       | L   |     |
|               | 1    | 1    | 1  | 1  | B           |     W       |     | L   |
| Long Word     | 0    | 0    | 0  | 0  | B W L       | W L         | L   | L   |
|               | 0    | 0    | 0  | 1  | B W         | W L         | L   |     |
|               | 0    | 0    | 1  | 0  | B W         |     W       | L   | L   |
|               | 0    | 0    | 1  | 1  | B           |     W       |     | L   |

---

## Page 88

# Byte Data Select Generation for 16- and 32-Bit Ports

| Signal | Description                      |
|--------|----------------------------------|
| UUD    | Upper Upper Data (32-Bit Port)   |
| UMD    | Upper Middle Data (32-Bit Port)  |
| LMD    | Lower Middle Data (32-Bit Port)  |
| LLD    | Lower Lower Data (32-Bit Port)   |
| UD     | Upper Data (16-Bit Port)         |
| LD     | Lower Data (16-Bit Port)         |

**Figure 5-15. Byte Data Select Generation for 16- and 32-Bit Ports**

5-17

---

## Page 89

# 5.2 BUS OPERATION

Transfer of data between the processor and other devices involves the following signals:

1. Address Bus A0 through A31,
2. Data Bus D0 through D31, and
3. Control Signals.

The address and data buses are parallel, non-multiplexed buses used to transfer data with an asynchronous bus protocol. In all bus cycles, the bus master is responsible for deskewing all signals issued at both the start and the end of the cycle. In addition, the bus master is responsible for deskewing the acknowledge and data signals from the slave devices.

The following sections explain the data transfer operations, bus arbitration functions, and exception processing.

## 5.2.1 Read Cycles

During a read cycle, the processor receives data from a memory or peripheral device. The processor reads bytes in all cases. The MC68020 will read a byte, or bytes, as determined by the operand size and alignment. See 5.1 OPERAND TRANSFER MECHANISM. If the DSACKx inputs or BERR are not asserted during the sample window of the falling edge of S2, wait cycles will be inserted in the bus cycle until either DSACK1/DSACK0 or BERR is recognized as being asserted.

A flowchart of a long word read cycle is shown in Figure 5-16 with positional signal information shown in Figure 5-17. A flowchart of a byte read cycle is shown in Figure 5-18 with byte and word read cycle timing shown in Figure 5-19. Actual read cycle timing diagrams specified in terms of clock periods are shown in SECTION 10 ELECTRICAL SPECIFICATIONS.

### Figure 5-16. Long Word Read Cycle Flowchart

| BUS MASTER | SLAVE |
|------------|-------|
| **Address Device** | **Present Data** |
| 1) Set R/W to Read | 1) Decode Address |
| 2) Drive Function Code on FC0-FC2 | 2) Place Data on D0-D31 |
| 3) Drive Address on A0-A31 | 3) Assert Data Transfer and Size Acknowledge (DSACKx) |
| 4) Drive SIZ0/SIZ1 (Four Bytes) | |
| 5) Assert S0/S1 for One-Half Clock | **Terminate Cycle** |
| 6) Assert Address Strobe (AS) | 1) Remove Data from D0-D31 |
| 7) Assert Data Strobe (DS) | 2) Negate DSACK |
| 8) Assert Data Buffer Enable (DBEN) | |
| **Acquire Data** | |
| 1) Latch Data | |
| 2) Negate DS | |
| 3) Negate AS | |
| 4) Negate DBEN | |
| **Start Next Cycle** | |

---

## Page 90

# Long-Word Read Cycle Timing (32-Bit Data Port)

| Signal  | Timing  |
|---------|---------|
| CLK     | S0, S2, S4 |
| A2-A31  |          |
| A1      |          |
| A0      |          |
| FC0-FC2 |          |
| SIZ1    |          |
| SIZ0    |          |
| R/W     |          |
| ECS     |          |
| \*OCS   |          |
| AS      |          |
| DS      |          |
| DSACK0  |          |
| DSACK1  |          |
| DBEN    |          |
| D0-D31  | Read     |

*Figure 5-17. Long-Word Read Cycle Timing (32-Bit Data Port)*

5-19

---

## Page 91

# BUS MASTER

## Address Device

1. Set R/W to Read
2. Drive Function Code on FC0-FC2
3. Drive Address on A0-A31
4. Drive SIZE/SIZ1 (One Byte)
5. Assert E/CS/OCS for One-Half Clock
6. Assert Address Strobe (AS)
7. Assert Data Strobe (DS)
8. Assert Data Buffer Enable (DBEN)

## Present Data

1. Decode Address
2. Place Data on D0-D31, D16-D23, DB-D15, or D0-D7
   - (Based on A0, A1, and Bus Width)
3. Assert Data Transfer and Size Acknowledge (DSACKx)

## Acquire Data

1. Latch Data
2. Negate DS
3. Negate AS
4. Negate DBEN

## Terminate Cycle

1. Remove Data from D0-D31
2. Negate DSACK

## Start Next Cycle

---

**Figure 5-18. Byte Read Cycle Flowchart**

---

## Page 92

# Byte and Word Read Cycle Timing (32-Bit Data Port)

| Signal  | Timing  |
|---------|---------|
| CLK     | S0 S2 S4 S0 S2 S4 S0 S2 S4 |
| A2-A31  |        |
| A1      |        |
| A0      |        |
| FC0-FC2 |        |
| SI21    |        |
| SI20    |        |
| R/W     |        |
| E\CS    |        |
| O\CS    |        |
| AS      |        |
| DS      |        |
| DSACK0  |        |
| DSACK1  |        |
| DBEN    |        |
| D24-D31 | OP2    |
| D16-D23 | OP3    |
| D8-D15  | OP3    |

*Word Read* 
*Byte Read*

**Figure 5-19. Byte and Word Read Cycle Timing (32-Bit Data Port)**

5-21

---

## Page 93

# 5.2.2 Write Cycle

During a write cycle, the processor sends data to memory or a peripheral device. The function of the operand transfer mechanism during a write cycle is identical to that during a read cycle. See **5.1 OPERAND TRANSFER MECHANISM**.

A flowchart of write cycle operation for words is shown in Figure 5-20. Byte and word write cycle timing is shown in Figure 5-21. The actual write cycle timing diagrams specified in terms of clock periods and details of both word and byte write cycle operations are given in **SECTION 10 ELECTRICAL SPECIFICATIONS**.

```
BUS MASTER

Address Device
1) Set R/ W to Write
2) Drive Function Code on FC0-FC2
3) Drive Address on A0-A31
4) Drive Size on SIZ0-SIZ1 (Four Bytes)
5) Assert ECS/ OCS for One-Half Clock
6) Assert Address Strobe (AS)
7) Assert Data Buffer Enable (DBEN)
8) Place Data on Data Bus
9) Assert Data Strobes (DS)

Terminate Output Transfer
1) Negate DS
2) Negate AS
3) Remove Data from D0-D31
4) Negate DBEN

Start Next Cycle
```

```
SLAVE

Present Data
1) Decode Address
2) Latch Data
3) Assert Data and Size Acknowledge (DSACK)

Terminate Cycle
1) Negate DSACK
```

Figure 5-20. Write Cycle Flowchart

# 5.2.3 Read-Modify-Write Cycle

The read-modify-write cycle performs a read(s), modifies the data in the arithmetic-logic unit and writes the data back to the same address(es). In the M68000 architecture this process is indivisible. During the entire read-modify-write sequence the MC68020 asserts the RMC signal to indicate that an indivisible operation is occurring. The MC68020 will not issue a bus grant (BG) in response to a bus request (BR) during this operation.

The read-modify-write sequence is implemented to provide a means for secure inter-task and/or inter-processor communication.

The test and set (TAS) and compare and swap (CAS and CAS2) instructions are the only MC68020 instructions which utilize this feature.

---

## Page 94

# Byte and Word Write Cycle Timing (32-Bit Data Port)

| Signal    | Waveform           |
|-----------|--------------------|
| CLK       | S0 S2 S4 S0 S2 S4  |
| A2-A31    |                    |
| A1        |                    |
| A0        |                    |
| FC0-FC2   |                    |
| SIZ1      |                    |
| SIZ0      |                    |
| R/W       |                    |
| ECS       |                    |
| OCS       |                    |
| AS        |                    |
| DS        |                    |
| DSACK0    |                    |
| DSACK1    |                    |
| DBEN      |                    |
| D24-D31   | OP2 OP3            |
| D16-D23   | OP3 OP3            |
| D8-D15    | OP2 OP3            |
| D0-D7     | OP3 OP3            |

*Word Write* → *Byte Write*

**Figure 5-21**. Byte and Word Write Cycle Timing (32-Bit Data Port)

5-23

---

## Page 95

# Read-Modify-Write Cycle Operation

A flowchart of the read-modify-write cycle operation is shown in Figure 5-22. For the CAS and CAS2 instructions, the operand read(s) and optional operand write(s) will use the dynamic bus sizing and operand misalignment capabilities of the processor to transfer up to two or four long word operands respectively. Thus, within both the read and write phases of the indivisible cycle, there may be up to eight bus cycles to different addresses. Note that this can severely impact bus arbitration latency if CAS or CAS2 operands are not long word aligned in a 32-bit port. Figure 5-23 depicts positional clock information for the read-modify-write operation. Actual timing diagrams specified in terms of clock periods are given in SECTION 10 ELECTRICAL SPECIFICATIONS.

## Flowchart

![Figure 5-22. Read-Modify-Write Cycle Flowchart](#)

### Legend

| Symbol | Description |
|--------|-------------|
| A      | If CAS2 Instruction and Only One Operand Read, Then Go to A; If Operands Do Not Match Then go to C; Else Go to B |
| B      |             |
| C      |             |
| D      | If CAS2 Instruction and Only One Operand Written Then Go to D Else Go to E |
| E      |             |

### Steps

#### Bus Master

1. **Lock Bus**  
   - Assert RMC

2. **Start Input Transfer**  
   1. Drive R/W to Read  
   2. Drive Function Code on FC0-FC2  
   3. Drive Address on A0-A31  
   4. Drive SIZ0-SIZ1  
   5. Assert ECS/OCS for One-Half Clock  
   6. Assert Address Strobe (AS)  
   7. Assert Data Strobe (DS)  
   8. Assert DBEN  

3. **Terminate Input Transfer**  
   1. Latch Data  
   2. Negate AS  
   3. Negate DS  
   4. Negate DBEN  
   5. Start Data Modification  

4. **Start Output Transfer**  
   1. Set R/W to Write  
   2. Assert ECS/OCS for One-Half Clock  
   3. Assert AS  
   4. Assert DBEN  
   5. Place Data on D0-D31  
   6. Assert Data Strobe (DS)  

5. **Terminate Output Transfer**  
   1. Negate DS  
   2. Negate AS  
   3. Remove Data from D0-D31  
   4. Negate DBEN  

6. **Unlock Bus**  
   - Negate RMC  

7. **Start Next Cycle**  


#### Slave

1. **Present Data**  
   1. Decode Address  
   2. Place Data on D0-D31  
   3. Assert Data and Size Acknowledge (DSACKx)  

2. **Terminate Cycle**  
   1. Remove Data from D0-D31  
   2. Negate DSACK  

3. **Accept Data**  
   1. Store Data on D0-D31  
   2. Assert Data and Size Acknowledge (DSACKx)  

4. **Terminate Cycle**  
   - Negate DSACKx  

*Figure 5-22. Read-Modify-Write Cycle Flowchart*

---

## Page 96

# Read-Modify-Write Cycle Timing

## (32-Bit Port, CAS Instruction)

| Signal      |
|-------------|
| CLK         |
| A0-A31      |
| FC0-FC2     |
| SIZ0-SIZ1   |
| R/W         |
| RMC         |
| ECS         |
| AS          |
| DS          |
| DSACK0      |
| DSACK1      |
| DBEN        |
| D0-D31      |
| BG          |

### Figure 5-23

Indivisible Cycle

--- 

5-25

---

## Page 97

# 5.2.4 CPU Space Cycles

Normal processor bus operations fall into two distinct classes: those which reference program areas and those which access data areas, as defined by the function code outputs. See 4.3 FUNCTION CODE SIGNALS (FC0-FC2). A third class of operation incorporates those processor functions which do not properly fall into one of the above categories. These cycles are classified as CPU space cycles (FC0-FC2 = 111) and include interrupt acknowledge, breakpoint, module operations, and coprocessor communications. The CPU space type is encoded on A16-A19 during a CPU space operation and indicates the function that the processor is performing. On the MC68020, four of the encodings are implemented as shown in Figure 5-24.

All unused encodings are reserved by Motorola for future extension of CPU space functions.

## 5.2.4.1 INTERRUPT OPERATION

The following paragraphs describe the recognition and acknowledgement of interrupts for the MC68020. See 6.3.2 Interrupts for interrupt processing details.

### 5.2.4.1.1 Interrupt Levels

The M68000 architecture supports seven levels of prioritized interrupts (level seven being the highest priority). Devices may be chained externally within interrupt priority levels, allowing an unlimited number of devices to interrupt the processor. Interrupt recognition and subsequent processing is based on the encoded state of the IPL0-IPL2 control inputs and the current processor priority set in the interrupt priority mask (I2, I1, I0) of MC68020 status register. Interrupt request level seven (IPL0/IPL1/IPL2 = HHH) indicates that no interrupt service is requested. When an interrupt level one through six is requested via IPL0-IPL2, the processor compares the interrupt request level to the interrupt mask in order to determine whether the interrupt should be processed. Interrupt requests are ignored for all interrupt request levels that are less than or equal to the current processor priority determined by the interrupt mask. Level seven interrupts are non-maskable and are discussed further in 6.3.2 Interrupts.

| Function Code | Address Bus                                    |
|---------------|------------------------------------------------|
|               | 23   | 19   | 16   | 4    | 2   | 0            |
| Breakpoint Acknowledge | 1 1 1 | 0 0 0 0 0 0 0 0 0 0 0 0 | 0 0 0 0 | 0 0 0 0 0 0 0 0 0 | BKPT # 0 0 |
| Access Level Control | 1 1 1 | 0 0 0 0 0 0 0 0 0 0 0 0 | 0 0 0 1 | 0 0 0 0 0 0 0 0 0 | MMU REG |
| Coprocessor Comm. | 1 1 1 | 0 0 0 0 0 0 0 0 0 0 1 0 | 0 1 0 | CPID | 0 0 0 0 0 0 | CP REG |
| Interrupt Acknowledge | 1 1 1 | 1 1 1 1 1 1 1 1 1 1 1 1 | 1 1 1 | 1 1 1 1 1 1 1 1 1 | LEVEL 1 |

*Figure 5-24. MC68020 CPU-Space Address Encoding*

---

## Page 98

Table 5-7 shows the relationship between the actual requested interrupt level, the interrupt control lines (IPL0-IPL2), and the interrupt mask levels required for recognition of the requested interrupt.

### Table 5-7. Interrupt Control Line Status for Each Requested Interrupt Level and Corresponding Interrupt Mask Levels

| Requested Interrupt Level | Control Line Status | Interrupt Mask Level Required for Recognition |
|---------------------------|---------------------|-----------------------------------------------|
|                           | IPL2 | IPL1 | IPL0  |                                               |
| 0*                        | High | High | High  | N/A*                                          |
| 1                         | High | High | Low   | 0                                             |
| 2                         | High | Low  | High  | 0-1                                           |
| 3                         | High | Low  | Low   | 0-2                                           |
| 4                         | Low  | High | High  | 0-3                                           |
| 5                         | Low  | High | Low   | 0-4                                           |
| 6                         | Low  | Low  | High  | 0-5                                           |
| 7                         | Low  | Low  | Low   | 0-7                                           |

\* Indicates that no interrupt is requested.

#### 5.2.4.1.2 Recognition of Interrupts

To ensure that an interrupt will be recognized, the following rules should be followed:

1) The incoming interrupt request level must be at a higher priority level than the mask level set in the status register (except for level seven, the non-maskable interrupt).

2) The IPL0-IPL2 interrupt control lines must be held at the interrupt request level until the MC68020 acknowledges the interrupt. See 5.2.4.1.3 Interrupt Acknowledge.

The above rules guarantee that the interrupt will be processed; however, the interrupt could also be processed if the request is taken away before the IACK bus cycle.

The MC68020 input synchronization circuitry for the IPL0-IPL2 control lines samples these inputs on consecutive falling edges of the processor clock in order to synchronize and debounce these signals. An interrupt request that is held constant for two consecutive clock periods is considered a valid input, and therefore it is possible that an interrupt request that is held for as short a period as two clock cycles could be recognized.

Interrupts recognized through the process described above do not force immediate exception processing but are made pending. Only those interrupt requests which exceed the current processor priority are made pending, after the synchronization and debounce delay, as described previously, and will cause the assertion of IPEND, signalling to external devices that the MC68020 has an interrupt pending. Exception processing for a pending interrupt commences at the next instruction boundary, providing that a higher priority exception is not also valid. See 4.7.2 Interrupt Pending (IPEND).

#### 5.2.4.1.3 Interrupt Acknowledge Sequence (IACK)

When there is a pending interrupt at an instruction boundary, the MC68020 initiates interrupt processing, provided that no higher priority exceptions are pending. See 6.2 EXCEPTION PROCESSING. In order to correctly service an interrupt request, the processor must first determine the starting location of the interrupt service routine corresponding to the requested service.

---

## Page 99

# Exception Vectors

The M68000 Family supports acquisition of this information with the interrupt acknowledge cycle, during which the processor acquires externally, or generates internally, the interrupt vector number. See **6.2.1 Exception Vectors**.

The MC68020 supports acquisition of the interrupt vector number by two methods. For those devices that have a vector register, the device may pass the vector to the processor over the data bus during the IACK cycle. For those devices that cannot supply an interrupt vector, the MC68020 uses internally generated autovectors. The MC68020 IACK sequence is the same for both cases, but the response of the interrupting device differs.

At the beginning of the IACK cycle, the processor sets the function code and A16-A19 to indicate CPU space seven, echoes the interrupt level being acknowledged on A1-A3 and drives the remainder of the address bus high to indicate that the CPU space access is an interrupt acknowledge cycle. The interrupting device then either places an interrupt vector number on the least significant byte of its data port and asserts DSACK0/DSACK1 to indicate its port size, or it asserts AVEC to request that the processor internally generates the vector number corresponding to the requested interrupt level. Further detail of the IACK cycle is provided in Figures 5-25, 5-26, and 5-27.

## Interrupt Acknowledge Sequence Flowchart

| **PROCESSOR** | **INTERRUPTING DEVICE** |
|---------------|------------------------|
| Acknowledge Interrupt | Request Interrupt |
| 1) Compare Interrupt Request Level with Interrupt Mask | |
| 2) Set R/W to Read | Provide Vector Information |
| 3) Set Function Code to CPU Space | 1) Place Vector Number of Least Significant Byte of Data Port (Depends on Port Size) |
| 4) Place Interrupt Level on A1, A2, and A3. Type Field = IACK | 2) Assert DSACKx or 1) Assert AVEC for Automatic Generation of Vector Number |
| 5) Set Size to Byte | |
| 6) Assert Address Strobe (AS) and Data Strobe (DS) | Release |
| Acquire Vector Number | 1) Negate DSACKx |
| 1) Latch Vector Number | |
| 2) Negate DS and AS | |
| Start Interrupt Processing | |

**Figure 5-25. Interrupt Acknowledge Sequence Flowchart**

---

## Page 100

# Figure 5-26. Interrupt Acknowledge Cycle Timing

| Signal   | Timing                           |
|----------|----------------------------------|
| CLK      | S0 S2 S4 S0 S2 S4 S0 S2 S4 S0 S2 |
| A4-A31   |                                  |
| A1-A3    | Interrupt Level                  |
| A0       |                                  |
| FC0-FC2  |                                  |
| SIZ1     |                                  |
| SIZ0     |                                  |
| R/W      |                                  |
| ECS      |                                  |
| OCS      |                                  |
| AS       |                                  |
| DS       |                                  |
| DSACK0   |                                  |
| DSACK1   |                                  |
| DBEN     |                                  |
| D24-D31  | Vector Number From 8-Bit Port    |
| D16-D23  | Vector Number From 16-Bit Port   |
| D0-D7    | Vector Number From 32-Bit Port   |
| IPL0-IPL2|                                  |

| Cycle                  | Interval            |
|------------------------|---------------------|
| Read                   |                     |
| Interrupt Acknowledge  |                     |
| Write Stack            |                     |

5-29

---

## Page 101

# Autovector Operation Timing

![Autovector Operation Timing Diagram](image-url)

| Signal     | Timing          |
|------------|-----------------|
| CLK        | S0 S2 S4 S0 S2 S4 S0 S2 S4 S0 S2 |
| A4-A31     |                 |
| A1-A3      | Interrupt Level |
| A0         |                 |
| FC0-FC2    |                 |
| SIZ1       |                 |
| SIZ0       |                 |
| R/ W       |                 |
| ECS        |                 |
| OCS        |                 |
| AS         |                 |
| DS         |                 |
| DSACK0     |                 |
| DSACK1     |                 |
| DBEN       |                 |
| D0-D31     |                 |
| IPL0-IPL2  |                 |
| AVEC       |                 |

*Figure 5-27. Autovector Operation Timing*

\[Read\] — \[Interrupt Acknowledge\] — \[Autovector\] — \[Write Stack\]

---

## Page 102

# 5.2.4.1.4 Spurious Interrupt

If, during the interrupt acknowledge cycle, no device responds by asserting DSACK0/DSACK1 or AVEC, BERR should be asserted to terminate the vector acquisition. The processor separates the processing of this error from a bus error by fetching the spurious interrupt vector instead of the bus error vector. The processor then proceeds with the usual interrupt exception processing.

# 5.2.4.1.5 IACK Generation

In order to inform external devices that the processor is performing an interrupt acknowledge cycle, it is normal to generate IACK signals for each of the seven interrupt levels. The IACK signal for a particular level can be derived by decoding the interrupt level from A1-A3 and qualifying this with the function codes high (CPU space), the CPU space type (A16-A19) high (type $F), and address strobe (AS) asserted.

# 5.2.4.2 BREAKPOINT ACKNOWLEDGE CYCLE

When a breakpoint instruction is executed, the MC68020 performs a word read from the CPU space, type 0, at an address corresponding to the breakpoint number (bits [2:0] of the opcode). If this bus cycle is terminated by BERR, the processor then proceeds to perform illegal instruction exception processing. If the bus cycle is terminated by DSACKx, the processor uses the data returned on D16-D31 (for 16-bit port) or two reads from D24-D31 (for 8-bit port) to replace the breakpoint instruction in the internal instruction pipeline, and begins execution of that instruction. The breakpoint operation flow is shown in Figure 5-28. Figures 5-29 and 5-30 show the timing diagrams for the breakpoint acknowledge cycle with the instruction opcodes supplied on the cycle and with an exception signaled, respectively.

---

**| Figure 5-28. MC68020 Breakpoint Operation Flow |**

| Step | Processor Actions |
| ---- | ----------------- |
| 1    | Set R/W to Read |
| 2    | Set Function Code to CPU Space |
| 3    | Place CPU Space Type 0 on A16-A19 |
| 4    | Place Breakpoint Number on A2-A4 |
| 5    | Set SIZx to Word |
| 6    | Assert AS and DS |

| Step | External Device Actions |
| ---- | ----------------------- |
| 1    | Place Replacement Opcode on D16-D31 |
| 2    | Assert DSACKx or assert BERR to initiate exception processing |

If DSACK Asserted:
- 1) Latch Data
- 2) Negate AS and DS
- 3) Go to A

If BERR Asserted:
- 1) Negate AS and DS
- 2) Go to B

A
- 1) Place Latched Data in Instruction Pipeline
- 2) Continue Processing

B
- 1) Initiate Illegal Instruction Processing

---

5-31

---

## Page 103

# Breakpoint Acknowledge Cycle Timing (Opcode Returned)

| Signal  | Description                        |
|---------|------------------------------------|
| A20-A31 | Breakpoint Encoding [0000]         |
| A16-A19 | Breakpoint Number                  |
| A2-A15  |                                    |
| A1-A0   | CPU Space                          |
| FC0-FC2 |                                    |
| SIZ1    | Word                               |
| SIZ0    |                                    |
| R/W     |                                    |
| ECS     |                                    |
| OCS     |                                    |
| AS      |                                    |
| DS      |                                    |
| DSACK0  |                                    |
| DSACK1  |                                    |
| DBEN    |                                    |
| D24-D31 |                                    |
| D16-D23 |                                    |
| D8-D15  |                                    |
| D0-D7   |                                    |
| BERR    |                                    |
| HALT    | Breakpoint Acknowledge             |

- **Timing States:**
  - S0, S2, S4 repeating pattern
  - Read, Word Fetch, Instruction Execution

**Figure 5-29. Breakpoint Acknowledge Cycle Timing (Opcode Returned)**

5-32

---

## Page 104

# Breakpoint Acknowledge Cycle Timing

## Signal Diagram

### Clock (CLK)
```
 __    __    __    __    __   
|  |  |  |  |  |  |  |  |  |  
S0 S2 S4 S0 S2 S4 S0 S2 S4
```

### Address Lines
- **A20-A31**
- **A16-A19**  
  Breakpoint Encoding (0000)
- **A2-A15**  
  Breakpoint Number
- **A1-A0**  
  CPU Space
- **FC0-FC2**
- **SIZ1**
- **SIZ0**  
  Word

### Control Signals
- **R/W**
- **ECS**
- **OCS**
- **AS**
- **DS**
- **DSACK0**
- **DSACK1**
- **DBEN**

### Data Lines
- **D16-D23**
- **D24-D31**
- **D8-D15**
- **D0-D7**

### Status Signals
- **BERR**
- **HALT**  
  Breakpoint Acknowledge  
  Bus Error Asserted  
  Exception Stacking  

**Figure 5-30. Breakpoint Acknowledge Cycle Timing (Exception Signalled)**

Page 5-33

---

## Page 105

# 5.2.4.3 Coprocessor Operations

The MC68020 coprocessor interface allows for instruction-oriented communication between the processor and up to eight coprocessors. The bus communication required to support coprocessor operations is carried out in the MC68020 CPU space.

Coprocessor accesses utilize standard bus protocol except that the address bus supplies access information rather than an address. The CPU space type field (A16-A19) for a coprocessor operation is 0010. The coprocessor identification number is encoded in A13-A15 and A0-A5 indicate the coprocessor interface register to be accessed. The memory management unit of an MC68020 system is always identified by coprocessor ID zero and has an extended register select field (A0-A7) in CPU space 0001 for use by the CALLM and RTM access level checking mechanism.

# 5.2.5 Bus Error and Halt Operation

In a bus architecture that requires a handshake from an external device to signal that a bus cycle is complete, the possibility exists that the handshake might not occur. Since different systems require different maximum response times, a bus error input is provided; see 4.9.3 Bus Error (BERR). External circuitry must be used to determine the maximum duration between the assertion of address strobe (AS) and data transfer and size acknowledge (DSACKx) before issuing a bus error signal. When a BERR and/or HALT signal is received, the processor initiates a bus error exception sequence or retries the bus cycle.

In addition to a bus timeout indicator, the BERR input is used to indicate an access fault in a protected memory scheme or a page/segment fault in a virtual memory system. When an external memory management unit detects an invalid memory access, a bus error is generated to suspend execution of the current instruction.

# 5.2.5.1 Bus Error Operation

When the bus error signal is issued to terminate a bus cycle, the MC68020 may enter exception processing immediately following the bus cycle, or may defer processing the exception until it needs the data that it was attempting to access. Due to the highly pipelined architecture of the MC68020, the processor attempts to prefetch instructions ahead of the current program counter. If the MC68020 encounters a bus error during an instruction prefetch, the processor defers bus error exception processing until the faulted data is actually needed for execution. It is possible that bus error processing will not take place for a faulted access if changes in program flow (e.g., branches) make usage of the faulted data unnecessary.

The bus error signal will be recognized during a bus cycle in either of the following cases:

1. DSACKx and HALT are negated and BERR is asserted.
2. HALT and BERR are negated and DSACKx is asserted. BERR is then asserted within one clock cycle.
3. BERR and HALT asserted.

When the bus error condition is recognized, the current bus cycle is terminated in the normal fashion. Figures 5-31 and 5-32 show the timing diagrams for both the normal and the delayed bus error signals, assuming that the exception is taken. See 6.3.8 Bus Error for exception processing details.

---

## Page 106

# 5.2.5.2 RETRY OPERATION

When, during a bus cycle, the BERR and HALT inputs are both asserted by an external device, the processor enters the retry sequence. A delayed retry may be used, similar to the delayed bus error signal described above. Figures 5-33 and 5-34 show timing diagrams for both methods of retrying the bus cycle.

| Timing Diagram |
|----------------|
| CLK            |
| S0 S2 Sw Sw Sw S4 S0 S2 S4 |

| Signals                |
|------------------------|
| A0-A31                 |
| FC0-FC2                |
| SIZ1                   |
| SIZ0                   |
| R/\W                   |
| ECS                    |
| OCS                    |
| AS                     |
| DS                     |
| DSACK0                 |
| DSACK1                 |
| DBEN                   |
| D0-D31                 |
| HALT                   |
| BERR                   |

| Read Bus Error Detection | Internal Processing | Stack Write |

**Figure 5-31. Bus Error Timing (Exception Taken)**

5-35

---

## Page 107

# Figure 5-32. Delayed Bus Error (Exception Taken)

| Signal   | Description          |
|----------|----------------------|
| CLK      |                      |
| A0-A31   |                      |
| FC0-FC2  |                      |
| SIZ1     |                      |
| SIZ0     |                      |
| R/W      |                      |
| ECS      |                      |
| QCS      |                      |
| AS       |                      |
| DS       |                      |
| DSACK0   |                      |
| DSACK1   |                      |
| DBEN     |                      |
| D0-D31   |                      |
| IPL0-IPL2|                      |
| HALT     |                      |
| BERR     |                      |

- Write Bus Error
- Internal Processing
- Stack Write

5-36

---

## Page 108

# Bus Cycle Retry Timing

| Signal   | Description   |
|----------|---------------|
| CLK      | Clock         |
| A0-A31   | Address Bus   |
| FC0-FC2  | Function Code |
| SIZ1     | Size Code Bit 1|
| SIZ0     | Size Code Bit 0|
| R/W      | Read/Write    |
| ECS      | Enable Chip Select |
| OCS      | Output Chip Select |
| AS       | Address Strobe |
| DS       | Data Strobe    |
| DSACK0   | Data Transfer Acknowledge 0 |
| DSACK1   | Data Transfer Acknowledge 1 |
| D0-D31   | Data Bus      |
| IPL0-IPL2| Interrupt Priority Level |
| BERR     | Bus Error     |
| HALT     | Halt          |

**Figure 5-33. Bus Cycle Retry Timing**

Read | Halt | Rerun

5-37

---

## Page 109

# Delayed Retry Operation Timing

| | | | | | | |
|---|---|---|---|---|---|---|
| CLK | S0 | S2 | Sw | S4 | S0 | S2 | S4 |
| A0-A31 | | | | | | | |
| FC0-FC2 | | | | | | | |
| SIZ1 | | | | | | | |
| SIZ0 | | | | | | | |
| R/W | | | | | | | |
| ECS | | | | | | | |
| OCS | | | | | | | |
| AS | | | | | | | |
| DS | | | | | | | |
| DSACK0 | | | | | | | |
| DSACK1 | | | | | | | |
| D0-D31 | | | | | | | |
| IPL0-IPL2 | | | | | | | |
| BERR | | | | | | | |
| HALT | | | | | | | |

Figure 5-34. Delayed Retry Operation Timing

5-38

---

## Page 110

The processor terminates the bus cycle, places the control signals in their inactive state and does not run another bus cycle until the BERR and HALT signals are negated by external logic. The processor then retries the previous cycle using the same access information (address, function code, size, etc.). The BERR signal should be negated before or in conjunction with the HALT signal.

The MC68020 imposes no restrictions on retrying any type of bus cycle. Specifically, any read or write cycle of a read-modify-write operation may be separately retried, since the RMC signal will remain asserted during the entire retry sequence.

## 5.2.5.3 HALT OPERATION

The HALT input signal to the MC68020 performs a halt/run/single-step function. The halt and run modes are somewhat self explanatory in that when the halt signal is constantly asserted the processor “halts” (does nothing) and when the HALT signal is constantly negated the processor “runs” (does something). Note that the HALT signal only halts the operation of the external bus, not the internal bus and execution unit. Thus, a program that resides in the cache and does not require use of the external bus will not be affected by the HALT signal.

The single-step mode is derived from correctly timed transitions on the HALT input. If HALT is asserted when the processor begins a bus cycle and remains asserted, that bus cycle will complete, but another cycle will not be allowed to start. When it is desired to continue, HALT is then negated and re-asserted when the next bus cycle is started. Thus, the single-cycle mode allows the user to proceed through (and debug) processor operations, one bus cycle at a time.

The timing required for correct single-step operation is detailed in Figure 5-35. Some care must be exercised to avoid harmful interactions between the BERR and HALT signals (see 5.2.5.2 RETRY OPERATION) when using the single-cycle mode as a debugging tool.

When the processor completes a bus cycle after recognizing that the HALT signal is active, the bus control signals are placed in the inactive state; but the address, function code, size, and read/write lines remain driven.

While the processor is honoring the halt request, bus arbitration performs as usual. See 5.2.6 Bus Arbitration. That is, halting has no effect on bus arbitration.

The single-step operation described above and the software trace capability allow the system debugger to trace single bus cycles, single instructions, or changes in program flow. These processor capabilities, along with a software debugging package, give complete debugging flexibility.

## 5.2.5.4 DOUBLE BUS FAULTS

When a bus error exception occurs, the processor attempts to stack several words containing information about the state of the machine. If a bus error exception occurs during the stacking operation, there have been two bus errors in a row. This is referred to as a double bus fault. When a double bus fault occurs, the processor halts and drives the HALT line low. Once a bus error exception has occurred, any additional bus error exception occurring before the execution of the first instruction of the bus error handler routine constitutes a double bus fault.

---

## Page 111

# Figure 5-35. Halt Operation Timing

| Signal  | Description |
|---------|-------------|
| CLK     | Clock signal showing S0, S2, S4 timing states|
| A0-A31  | Address bus lines |
| FC0-FC2 | Function code lines |
| SIZ0-SIZ1 | Size lines |
| R/W     | Read/Write control line |
| ECS     | External control signal |
| OCS     | Output control signal |
| AS      | Address strobe |
| DS      | Data strobe |
| DSACK0  | Data acknowledge 0 |
| DSACK1  | Data acknowledge 1 |
| DBEN    | Data bus enable |
| D0-D31  | Data bus lines |
| BERR    | Bus error |
| HALT    | Halt signal |
| BR      | Bus request |
| BG      | Bus grant |
| BGACK   | Bus grant acknowledge |

(Arbitration permitted while the processor is halted)

*Page 5-40*

---

## Page 112

Note that a bus cycle that is re-tried does not constitute a bus error exception and does not contribute to a double bus fault. Note also that this means that as long as the external hardware requests it, the processor will continue to retry the same bus cycle.

The occurrence of an address error, similar to that of a bus error, is classified as an exception that may contribute to a double bus fault condition. See **6.3.4 Address Error**.

The bus error input also has an effect on processor operation after the processor receives an external reset input. After reset, the processor reads the vector table to determine the address to start program execution and the initial value of the interrupt stack pointer. If a bus error or address error occurs while reading the vector table (or at any time before the first instruction is executed), the processor reacts as if a double bus fault has occurred and halts. Only an external reset can re-start a halted processor.

From the above conditions a double bus fault is defined as the occurrence of an address error or bus error during the exception processing for an address error, bus error, or reset exception.

### 5.2.6 Reset Operation

The `RESET` signal is a bidirectional signal that allows either the processor or an external device to reset the system. Figure 5-36 is a timing diagram for the power-up reset operation.

When the `RESET` signal is driven by an external device (for a minimum of 516 clock periods), it is recognized as an entire system reset, including the processor. The processor responds by completing any active bus cycle in an orderly fashion, and then

| CLK |               |               |               |            |     |
|-----|---------------|---------------|---------------|------------|-----|
|     | Plus 5 Volts  | t > 512 Clocks|               |            |     |
|     | VCC           | t < 4 Clocks  |               |            |     |
|     | RESET         |               |               |            |     |
|     | Bus Cycles    |               |               |            |     |
|     |               |               |               | 4 Clocks   |     |

Notes:

- Bus State Unknown:

```
  ┌──┐
  └──┘
```

- All Control Signals Inactive

  ```
  )(
  ```

- Data Bus In Read Mode

Figure 5-36. External Reset Operation Timing

---

## Page 113

# Bus Arbitration

reading the reset vector table entry (vector number zero, address $00000000) and loads it into the interrupt stack pointer (ISP). Vector table entry number one at address $00000004 is then read and loaded into the program counter. The processor initializes the status register to a mask level of seven with the T1/T0 and M bits cleared and the S bit set. The vector base register is initialized to $00000000 and the cache enable bit in the cache control register is cleared. No other registers are affected by the reset sequence.

When a reset instruction is executed, the processor drives the RESET pin for 512 clock cycles. In this case, the processor is resetting the rest of the system. Therefore, there is no effect on the internal state of the processor. All the internal registers of the processor and the status registers are unaffected by the execution of a reset instruction. All external devices connected to the RESET line are reset at the completion of the reset instruction. Figure 5-37 shows the timing information for the instruction.

Note that in order to cause an external reset in all cases, including when the processor is executing a reset instruction, the RESET signal must be driven as an input for 516 clock cycles. If the reset instruction will not be executed, or external logic can detect the assertion of RESET by the processor and compensate for that condition, the shorter assertion of RESET of ten clock cycles is all that is required to reset the processor.

## 5.2.7 Bus Arbitration

Bus arbitration is a technique used by bus master type devices to request, be granted, and acknowledge bus mastership. In its simplest form, the bus arbitration protocol consists of the following:

1. an external device asserts a bus request to the MC68020,
2. the processor asserts bus grant to indicate that the bus will be available at the end of the current bus cycle, and
3. the external device acknowledges that it has assumed bus mastership by asserting bus grant acknowledge.

---

## Page 114

# Processor Generated Reset Operation

| Signal  | Description  |
|---------|--------------|
| CLK     | Clock        |
| A0-A31  | Address Lines|
| FC0-FC2 | Function Codes|
| SIZ1    | Size Line 1  |
| SIZ0    | Size Line 0  |
| R/W     | Read/Write   |
| ECS     | External Control Signal |
| OCS     | On-Chip Select |
| AS      | Address Strobe |
| DS      | Data Strobe  |
| DSACK0  | Data Transfer Acknowledge 0 |
| DSACK1  | Data Transfer Acknowledge 1 |
| DBEN    | Data Bus Enable  |
| D0-D31  | Data Lines   |
| HALT    | Halt Signal  |
| RESET   | Reset Signal |

**Figure 5-37. Processor Generated Reset Operation**

---

## Page 115

# Bus Arbitration

Figure 5-38 is a flowchart showing the detail involved in bus arbitration for a single device. Figure 5-39 is a timing diagram for the same operation. This technique allows processing of bus requests during data transfer cycles.

## Figure 5-38. Bus Arbitration Flowchart for Single Request

| Processor                                               | Requesting Device                                                   |
|---------------------------------------------------------|---------------------------------------------------------------------|
| **Grant Bus Arbitration**                               | **Request the Bus**                                                 |
| 1) Assert Bus Grant (BG)                                | 1) Assert Bus Request (BR)                                          |
|                                                         | **Acknowledge Bus Mastership**                                     |
|                                                         | 1) External Arbitration Determines Next Bus Master                  |
|                                                         | 2) Next Bus Master Waits for Current Cycle to Complete             |
|                                                         | 3) Next Bus Master Asserts Bus Grant Acknowledge (BGACK) to Become New Master |
|                                                         | 4) Bus Master Negates BR                                           |
| **Terminate Arbitration**                               |                                                                     |
| 1) Negate BG and Wait for BGACK to be Negated           | **Operate as Bus Master**                                          |
|                                                         | 1) Perform Data Transfers (Read and Write Cycles)                  |
| **Re-Arbitrate or Resume Processor Operation**          | **Release Bus Mastership**                                         |
|                                                         | 1) Negate BGACK                                                    |

The timing diagram shows that the bus request (BR) is negated at the time that bus grant acknowledge (BGACK) is asserted. This type of operation is true for a system consisting of the processor and one device capable of bus mastership. In systems having a number of devices capable of bus mastership, the bus request line from each device is wire ORed to the processor. In such a system, it is possible that there could be more than one bus request asserted simultaneously.

The timing diagram in Figure 5-39 shows that the bus grant (BG) signal is negated a few clock cycles after the transition of the bus grant acknowledge signal. However, if bus requests are still pending after the negation of bus grant acknowledge, the processor will assert another bus grant within a few clock cycles after it was negated. This additional assertion of bus grant allows external arbitration circuitry to select the next bus master before the current bus master has completed using the bus. The following paragraphs provide additional information about the three steps in the arbitration process.

---

## Page 116

# Bus Arbitration Operation Timing

```
CLK
AO-A31
FC0-FC2
SIZ0/SIZ1
R/W
ECS
OCS
AS
DS
DSACK0
DSACK1
DBEN
D0-D31
BR
BG
BGACK
```

Processor ➔ ➔ | ➔ ➔ DMA Device ➔ ➔ | ➔ ➔ Processor

**Figure 5-39. Bus Arbitration Operation Timing**

Page 5-45

---

## Page 117

# 5.2.7.1 REQUESTING THE BUS

External devices capable of becoming bus masters request the bus by asserting the bus request (BR) signal. This is a wire-ORed signal (although it need not be constructed from open-collector devices) that indicates to the processor that some external device requires control of the bus. The processor is effectively at a lower bus priority level than the external device and relinquishes the bus after it has completed the current bus cycle if one has started.

If no acknowledge is received before the bus request signal is negated, the processor continues execution once it detects that the bus request is negated. This allows ordinary processing to continue if the arbitration circuitry inadvertently responded to noise or an external device determines that it no longer requires use of the bus before it has been granted mastership.

# 5.2.7.2 RECEIVING THE BUS GRANT

The processor asserts bus grant (BG) as soon as possible after receipt of the bus request. Normally this is immediately following internal synchronization but there are two exceptions to this rule. If the processor has made an internal decision to execute the next bus cycle but has not progressed far enough into the cycle to have asserted the address strobe (AS) signal, then bus grant will be delayed until AS is asserted to indicate to external devices that a bus cycle is in progress. The second exception occurs when a read-modify-write (RMW) cycle is in progress. The processor will not assert bus grant until the entire RMW cycle is complete. During the RMW operation, the RMC signal will be asserted to indicate that the bus is locked.

The bus grant signal may be routed through a daisy-chained network or through a specific priority-encoded network. The processor is not affected by the external method of arbitration as long as the protocol is obeyed.

# 5.2.7.3 ACKNOWLEDGEMENT OF MASTERSHIP

Upon receiving a bus grant, the requesting device waits until address strobe, data transfer and size acknowledge, and bus grant acknowledge are negated before asserting its own BGACK. The negation of the AS indicates that the previous master has completed its cycle; the negation of BGACK indicates that the previous master has released the bus. The negation of DSACKx indicates the previous slave has terminated its connection to the previous master. Note that in some applications DSACKx might not enter into this function. General purpose devices are then connected such that they are only dependent on address strobe. When bus grant acknowledge is asserted, the device is the bus master until it negates BGACK. Bus grant acknowledge should not be negated until after all bus cycles required by the alternate bus master are completed. Bus mastership is terminated at the negation of bus grant acknowledge.

The bus request from the granted device should be negated after bus grant acknowledge is asserted. If a bus request is still pending after the assertion of BGACK, another bus grant will be asserted within a few clocks of the negation of the bus grant. Refer to **5.2.7.4 BUS ARBITRATION CONTROL**. Note that the processor does not perform any external bus cycles before it reasserts bus grant.

---

## Page 118

# 5.2.7.4 Bus Arbitration Control

The bus arbitration control unit in the MC68020 is implemented with a finite state machine. As discussed previously, all asynchronous inputs to the MC68020 are internally synchronized in a maximum of two cycles of the system clock.

As shown in Figure 5-40, input signals labeled R and A are internally synchronized versions of the bus request and bus grant acknowledge pins respectively. The bus grant output is labeled G and the internal three-state control signal T. If T is true, the address, data, and control buses are placed in the high-impedance state when AS and RMC are negated. All signals are shown in positive logic (active high) regardless of their true active voltage level.

State changes (valid outputs) occur on the next rising edge of the clock after the internal signal is valid.

A timing diagram of the bus arbitration sequence during a processor bus cycle is shown in Figure 5-39. The bus arbitration sequence while the bus is inactive (i.e., executing internal operations such as a multiply instruction) is shown in Figure 5-41.

![Bus Arbitration State Diagram](https://your-image-url-here.jpg)

**Figure 5-40. Bus Arbitration State Diagram**

| R  | Bus Request                  |
|---|-----------------------------|
| A  | Bus Grant Acknowledge       |
| G  | Bus Grant                   |
| T  | Three-State Control to Bus Control Logic |
| X  | Don't Care                  |

**NOTE:** The G output will not be asserted while RMC is asserted.

---

## Page 119

# Bus Arbitration (Bus Inactive)

| Signal  | Description                                    |
|---------|------------------------------------------------|
| CLK     | Clock signal                                   |
| A0-A31  | Address bus                                    |
| FC0-FC2 | Function code bits                             |
| SIZ1    | Size control bit 1                             |
| SIZ0    | Size control bit 0                             |
| R/W     | Read/Write control                             |
| ECS     | External Cycle Start                           |
| OCS     | Output Cycle Start                             |
| AS      | Address Strobe                                 |
| DS      | Data Strobe                                    |
| DSACK0  | Data Transfer Acknowledge 0                    |
| DSACK1  | Data Transfer Acknowledge 1                    |
| DBEN    | Data Buffer Enable                             |
| D0-D31  | Data bus                                       |
| BR      | Bus Request                                    |
| BG      | Bus Grant                                      |
| BGACK   | Bus Grant Acknowledge                          |

- **Processor Read**: Indicates when the processor reads data.
- **Bus Inactive**: Indicates periods when the bus is inactive.
- **Arbitration Permitted**: Signifies when arbitration is permitted.
- **Alternate Master**: Indicates when an alternate master assumes control.
- **Processor**: Indicates the processor's status or control.

*Figure 5-41. Bus Arbitration (Bus Inactive)*

_Page 5-48_

---

## Page 120

# 5.2.8 The Relationship of DSACK, BERR, and HALT

In order to properly control termination of a bus cycle for a retry or a bus error condition, DSACKx, BERR, and HALT should be asserted and negated on the rising edge of the MC68020 clock. This will assure that when two signals are asserted simultaneously, the required setup time (#47) and hold time (#53) for both of them will be met during the same bus state. This, or some equivalent precaution, should be designed external to the MC68020.

The preferred bus cycle terminations may be summarized as follows (case numbers refer to Table 5-8).

- Normal Termination: DSACKx is asserted, BERR and HALT remain negated (case 1).
- Halt Termination: HALT is asserted at same time, or before DSACKx and BERR remains negated (case 2).
- Bus Error Termination: BERR is asserted in lieu of, at the same time, or before DSACKx (case 3) or after DSACKx (case 4) and HALT remains negated; BERR is negated at the same time or after DSACKx.
- Retry Termination: HALT and BERR are asserted in lieu of, at the same time, or before DSACKx (case 5) or after DSACKx (case 6); BERR is negated at the same time or after DSACKx, HALT may be negated at the same time, or after BERR.

## Table 5-8. DSACK, BERR, and HALT Assertion Results

| Case No. | Control Signal | Asserted on Rising Edge of State | Result                                 |
|----------|----------------|---------------------------------|----------------------------------------|
|          |                | N            | N + 2          |                                        |
| 1        | DSACKx         | A            | S              | Normal cycle terminate and continue.   |
|          | BERR           | NA           | NA             |                                        |
|          | HALT           | NA           | X              |                                        |
| 2        | DSACKx         | A            | S              | Normal cycle terminate and halt.       |
|          | BERR           | NA           | NA             | Continue when HALT removed.            |
|          | HALT           | A/S          | S              |                                        |
| 3        | DSACKx         | NA/A         | X              | Terminate and take bus error trap, possibly deferred. |
|          | BERR           | A            | S              |                                        |
|          | HALT           | NA           | NA             |                                        |
| 4        | DSACKx         | A            | X              | Terminate and take bus error trap, possibly deferred. |
|          | BERR           | NA           | A              |                                        |
|          | HALT           | NA           | NA             |                                        |
| 5        | DSACKx         | NA/A         | X              | Terminate and retry when HALT removed. |
|          | BERR           | A            | S              |                                        |
|          | HALT           | A/S          | S              |                                        |
| 6        | DSACKx         | A            | X              | Terminate and retry when HALT removed. |
|          | BERR           | NA           | A              |                                        |
|          | HALT           | NA           | A              |                                        |

### Legends

- **N** - The number of current even bus state (e.g., S2, S4, etc.)
- **A** - Signal is asserted in this bus state
- **NA** - Signal is not asserted in this state
- **X** - Don't care
- **S** - Signal was asserted in previous state and remains asserted in this state

---

## Page 121

# Table 5-8

Table 5-8 details the resulting bus cycle termination under various combinations of control signal sequences. The correct timing for negation of BERR and HALT should also be utilized to ensure predictable operation. For the bus cycle retry operation BERR must be negated prior to, or at the same time as HALT. DSACKx, BERR, and HALT may be negated when AS is negated. If DSACKx or BERR remain asserted into S2 of the next bus cycle, this may cause incorrect bus operation.

**EXAMPLE A:**

A system uses a watch-dog timer to terminate accesses to an unpopulated address space. The timer asserts BERR after time out (case 3).

**EXAMPLE B:**

A system uses error detection and correction on RAM contents. Designer may:

a) Delay DSACKx until data verified, and assert BERR and HALT, simultaneously to retry error cycle (case 5), or if valid assert DSACKx (case 1).  
b) Delay DSACKx until data verified, and assert BERR at same time as DSACKx if data in error (case 3).  
c) Return DSACKx prior to data verification, as described in the next section. If data is invalid, BERR is asserted on next clock cycle (case 4).  
d) Return DSACKx prior to data verification, if data is invalid assert BERR and HALT on next clock cycle (case 6). The memory controller may then correct the RAM prior to or during the retry.

## 5.2.9 Asynchronous Versus Synchronous Operation

### 5.2.9.1 Asynchronous Operation

To achieve clock frequency independence at a system level, the MC68020 can be used in an asynchronous manner. This requires using only the bus handshake lines (AS, DS, DSACK1, DSACK0, BERR, and HALT) to control the data transfer. Using this method, AS signals the start of a bus cycle and DS is used as a condition for valid data on a write cycle. Decode of the size outputs and lower address lines A1 and A0 provide strobes which indicate which portion of the data bus is active. The slave device (memory or peripheral) then responds by placing the requested data on the correct portion of the data bus for a read cycle or latching the data on a write cycle and asserting data transfer and size acknowledge (DSACK1/DSACK0) corresponding to the port size to terminate the cycle. If no slave responds, or the access is invalid, external control logic asserts the BERR, or BERR and HALT signal(s) to abort or retry the bus cycle.

The DSACKx signals are allowed to be asserted before the data from a slave device is valid on a read cycle. The length of time that DSACKx may precede data is given as parameter #31, and it must be met in any asynchronous system to insure that valid data is latched into the processor. Notice that there is no maximum time specified from the assertion of AS to the assertion of DSACKx. This is because the MPU will insert wait cycles in one clock period increments until DSACKx is recognized as asserted.

5-50

---

## Page 122

The **BERR** and/or **HALT** signals are allowed to be asserted after the **DSACKx** signal is asserted. **BERR** and/or **HALT** must be asserted within the time given as parameter #48 after **DSACKx** is asserted in any asynchronous system to insure proper operation. If this maximum delay time is violated, the processor may exhibit erratic behavior.

### 5.2.9.2 SYNCHRONOUS OPERATION

To support those systems which use the system clock as a signal to generate **DSACKx** and other asynchronous inputs, the asynchronous input setup time is given (parameter #47), and the asynchronous input hold time is given (parameter #53). If this setup and hold time is met for the assertion or negation of an input, such as **DSACKx**, the processor is guaranteed to recognize that signal level on that specific falling edge of the system clock. However, the converse is not true — if the input signal does not meet the setup and/or hold time, that level is not guaranteed not to be recognized. In addition, if the assertion of **DSACKx** is recognized on a falling edge of the clock, valid data will be latched into the processor (on a read cycle) on the next falling edge provided that the data meets the setup time (parameter #27). Given this situation, parameter #31 may be ignored. Note that if **DSACKx** is asserted for the required window around the falling edge of S2, no wait states will be incurred and the bus cycle will run at its maximum speed of three clock periods.

In order to assure proper operation in a synchronous system where **BERR** and/or **HALT** is asserted after **DSACKx**, **BERR** and/or **HALT** must meet the setup time (parameter #27A) prior to the falling edge of the clock one clock cycle are **DSACKx** is recognized as asserted. This setup time is critical for proper operation, and the MC68020 may exhibit erratic behavior if it is violated.

### ECS

The **ECS** (early cycle start) signal is provided on the MC68020 to provide the earliest possible indication that the processor is beginning a bus cycle. In a synchronous system, the **ECS** output can be utilized to initiate address decode in order to provide improved memory access time. However, the **ECS** output indicates only that the processor *may* be initiating a bus cycle. The MC68020 may initiate a bus cycle by driving the address, size, and function code outputs and asserting **ECS**, but if the processor finds the data in the on-chip instruction cache, the cycle will be aborted before asserting **AS**.

---

## Page 123

# Introduction

Lorem ipsum dolor sit amet, consectetur adipiscing elit. Sed non risus. Suspendisse lectus tortor, dignissim sit amet, adipiscing nec, ultricies sed, dolor. Cras elementum ultrices diam. Maecenas ligul

# Main Concepts

| Concept        | Description                            |
|----------------|----------------------------------------|
| Concept 1      | Nunc feugiat mi a tellus consequat imperdiet. Vestibulum sapien. Proin quam. Etiam ultrices. |
| Concept 2      | Suspendisse in justo eu magna luctus suscipit. Sed lectus. Integer euismod lacus luctus magna.                         |

# Application

Lorem ipsum dolor sit amet, consectetur adipiscing elit. Sed non risus. Suspendisse lectus tortor, dignissim sit amet, adipiscing nec, ultricies sed, dolor. Cras elementum ultrices diam. Maecenas ligula massa, varius a, semper congue, euismod non, mi. Proin porttitor, orci nec nonummy molestie, enim est eleifend mi, non fermentum diam nisl sit amet erat. Duis semper. Duis arcu massa, scelerisque vitae, consequat in, pretium a, enim. Pellentesque congue.

# Conclusion

Lorem ipsum dolor sit amet, consectetur adipiscing elit. Sed non risus. Suspendisse lectus tortor, dignissim sit amet, adipiscing nec, ultricies sed, dolor. Cras elementum ultrices diam. Maecenas ligula massa, varius a, semper congue, euismod non, mi. Proin porttitor.

---

## Page 124

# SECTION 6
## PROCESSING STATES

This section describes the behavior of the processor during instruction execution as governed by the processing state of the machine. The functions of the bits in the supervisor portion of the status register are explained, as well as the actions taken by the processor in response to exception conditions.

The processor is always in one of three processing states: normal, exception, or halted. The normal processing state occurs during instruction execution, including the bus cycles to fetch instructions and operands, and to store the results and communicate with a coprocessor, if necessary. The stopped condition, which the processor enters when a STOP instruction is executed, is a special case of the normal state in which no further bus cycles are generated.

The exception processing state is associated with interrupts, trap instructions, tracing, and other exceptional conditions. The exception may be internally generated by an instruction or by an unusual condition arising during the execution of an instruction. Exception processing can also be initiated by conditions external to the processor such as an interrupt, a bus error, a reset, or a coprocessor primitive command. Exception processing is designed to provide an efficient context switch so that the processor may quickly and gracefully handle unusual conditions.

The halted processing state is caused by a catastrophic system failure. For example, if during the exception processing of a bus error another bus error occurs, the processor assumes that the system is unusable and halts. Only an external reset can restart a halted processor. Note, a processor in the stopped state is not in the halted state.

## 6.1 PRIVILEGE STATES

The processor operates at one of two levels of privilege: the user level or the supervisor level. These levels are ordered, with the supervisor level being of higher privilege than the user level. Not all processor instructions are permitted to execute in the lower-privileged user state, but all are available in the supervisor state. The privilege level can be used by external memory management devices to control and translate accesses, and internally by the processor in order to choose between the user stack pointer and the supervisor stack pointer during operand references.

The MC68020 provides a mechanism to allow external hardware to enforce up to 256 privilege levels within the user level of privilege. This mechanism is an optional part of the module call/return operations described in _APPENDIX D ADVANCED TOPICS_.

---

## Page 125

# 6.1.1 Use of Privilege States

The privilege level is a mechanism for providing security in a computer system. User programs may access only their own code and data areas, and can be restricted from accessing other information. User program behavior is more easily guaranteed when errors by other programs in the system cannot affect it.

The privilege mechanism provides security by allowing most programs to execute in user state. Here accesses are controlled, and their effects on other parts of the system are limited. The operating system typically executes in the supervisor state, has access to all resources, performs the overhead tasks for the user state programs, and coordinates their activities.

# 6.1.2 Supervisor States

The supervisor state is the higher privilege state. For instruction execution, the supervisor state is determined by the S bit of the status register; if the S bit is set, the processor is in the supervisor state, and all instructions are executable. The bus cycles generated by instructions that are executed in the supervisor state are normally classified as supervisor references, which is reflected in the values placed on the function code pins FC0-FC2.

The MC68020 allows a minor distinction of supervisor activities, based on the M bit of the status register. The purpose of the M bit is to allow separation of task related and asynchronous, I/O related supervisor tasks, since in a multi-tasking operating system it is more efficient to have a supervisor stack space associated with each user task and a separate stack space for interrupt associated tasks. Thus, the master stack may be used to contain task control information for the currently executing user task while the interrupt stack is used for interrupt task control information and temporary storage. When a user task switch is required, the master stack pointer is loaded with a new value that points to the new task context, while still maintaining a valid, independent stack space for interrupts.

When the M bit is clear, the MC68020 is in the interrupt state and operation is the same as the MC68000, MC68008, MC68010, and MC68012 supervisor state (this is the default condition after reset). The processor uses the interrupt stack pointer (ISP) when it references the system stack pointer (SSP). When the M bit is set, the processor is in the master state and the processor uses the master stack pointer (MSP) when it references the system stack pointer (SSP). Whether the M bit is set or clear does not affect execution of privileged instructions. The M bit may be set or cleared by an instruction that modifies the status register (MOVE to SR, ANDI to SR, EORI to SR, ORI to SR and RTE). Also, the processor saves the M bit configuration and clears it in the SR as part of the exception processing for interrupts.

All exception processing is done in the supervisor state. The bus cycles generated during exception processing are classified as supervisor references. All stacking operations during exception processing use the active supervisor stack pointer.

---

## Page 126

# 6.1.3 User State

The user state is the lower privilege state. For instruction execution, the user state is determined by the S bit of the status register; if the S bit is clear, the processor is executing instructions in the user state.

Most instructions execute both in the user state and in the supervisor state. However, some instructions which have important system effects are made privileged and are restricted to use in the supervisor state. For instance, user programs are not permitted to execute the STOP instruction or the RESET instruction. To insure that a user program cannot enter the privileged supervisor state, except in a controlled manner, the instructions which can modify the S bit in the status register are privileged. The TRAP #n instruction can be used to allow user program access to privileged services performed by the operating system in the supervisor state.

The bus cycles generated by an instruction executed in the user state are classified as user state references, as reflected by the address space values placed on the function code pins (FC0-FC2). This allows an external memory management device to distinguish between user and supervisor activity, and to control access to protected portions of the address map. While the processor is in the user state, those references made to either the system stack pointer implicitly, or address register seven (A7) explicitly, are always made relative to the user stack pointer (USP).

# 6.1.4 Change of Privilege State

The only way for the processor to change from the user to the supervisor privilege level is through exception processing, which causes a change from the user state to one of the supervisor states and can cause a change from the master state to the interrupt state. Exception processing saves the current state of the S and M bits of the status register on the active supervisor stack, and the S bit is set, forcing the processor into the supervisor state. Also, if the exception being processed is an interrupt and the M bit is set, it will be cleared to put the processor into the interrupt state. Instruction execution proceeds in the supervisor state to handle the exception condition.

A transition from supervisor to user state can be caused by the following instructions: RTE, MOVE to SR, ANDI to SR, and EORI to SR. The MOVE, ANDI, and EORI to SR instructions execute at the supervisor privilege level, and then fetch the next instruction at the next sequential program counter address at the new privilege level determined by the new value of the S bit.

The RTE instruction examines the supervisor stack contents to determine which state restorations are required. If the frame on top of the stack was created by an interrupt, trap, or instruction exception, the RTE instruction fetches the saved status register and program counter from the supervisor stack, and restores each into its respective register. The processor then continues execution at the restored program counter address and at the privilege level determined by the S bit of the restored status register.

If the frame on top of the stack was created by a faulted bus cycle, the RTE instruction restores the entire saved machine state from the stack. 

---

6-3

---

## Page 127

# 6.1.5 Address Space Types

Address space classification is generated by the processor according to the type of access required during each bus cycle. This allows external translation of addresses, control of access, and differentiation of special processor states, such as interrupt acknowledge. Table 6-1 lists the types of accesses and their respective address space encodings.

## Table 6-1. Address Space Encodings

| FC2 | FC1 | FC0 | Address Space                  |
|-----|-----|-----|--------------------------------|
| 0   | 0   | 0   | (Undefined, Reserved)*         |
| 0   | 0   | 1   | User Data Space                |
| 0   | 1   | 0   | User Program Space             |
| 0   | 1   | 1   | (Undefined, Reserved)*         |
| 1   | 0   | 0   | (Undefined, Reserved)*         |
| 1   | 0   | 1   | Supervisor Data Space          |
| 1   | 1   | 0   | Supervisor Program Space       |
| 1   | 1   | 1   | CPU Space                      |

\* Address space 3 is reserved for user definition, while 0 and 4 are reserved for future use by Motorola.

User program and data accesses have no predefined memory locations. The supervisor data space also has no predefined locations. During reset, the first two long words at memory location zero in the supervisor program space are used for processor initialization. No other memory locations are explicitly defined by the processor.

# 6.1.6 CPU Space

The CPU space is not intended for general instruction execution, but is reserved for processor functions; that is, those bus cycles in which the processor must communicate with external devices for reasons beyond normal data movement associated with instructions. For example, all M68000 processors use the CPU space for interrupt acknowledge cycles. The MC68020 also makes CPU space accesses for breakpoints, coprocessor operations, and to support the module call/return mechanism.

Although the MOVES instruction can be used to generate CPU space bus cycles, this may interfere with proper system operation. Thus, the use of MOVES to access the CPU space should be done with caution.

# 6.2 EXCEPTION PROCESSING

A general description of exception processing is first presented to introduce the concepts of interrupts, traps, and tracing. Exception processing for coprocessor detected errors is not discussed in this section; refer to SECTION 8 COPROCESSOR INTERFACE DESCRIPTION for more details on coprocessor exception handling.

The processing of an exception occurs in four steps, with variations for different exception causes. During the first step, a temporary internal copy of the status register is made, and the status register is set for exception processing. In the second step, the exception vector is determined, and in the third step, the current processor context is saved. In the fourth step a new context is obtained, and the processor then proceeds with instruction processing.

---

## Page 128

# 6.2.1 Exception Vectors

The vector base register points to the base of the 1K byte exception vector table containing the 256 exception vectors. Exception vectors are memory pointers used by the processor to fetch the address of routines which will handle various exceptions. All exception vectors are one long word in length, except for the reset vector, which is two long words in length.

Exception vectors are selected by 8-bit vector numbers generated during exception processing. This vector number is multiplied by four to form the vector offset, which is added to the vector base register to obtain the address of the vector. All exception vectors are located in supervisor data space, except the reset vector which is located in supervisor program space. Vector numbers are generated internally or externally, depending on the cause of the exception. Table 6-2 provides the assignments of the exception vectors.

## Table 6-2. Exception Vector Assignments

| Vector Number(s) | Hex | Space | Assignment                                   |
|------------------|-----|-------|-----------------------------------------------|
| 0                | 000 | SP    | Reset: Initial Interrupt Stack Pointer        |
| 1                | 004 | SP    | Reset: Initial Program Counter                |
| 2                | 008 | SD    | Bus Error                                     |
| 3                | 00C | SD    | Address Error                                 |
| 4                | 010 | SD    | Illegal Instruction                            |
| 5                | 014 | SD    | Zero Divide                                    |
| 6                | 018 | SD    | CHK, CHK2 Instruction                          |
| 7                | 01C | SD    | cpTRAPcc, TRAPcc, TRAPV Instructions           |
| 8                | 020 | SD    | Privilege Violation                            |
| 9                | 024 | SD    | Trace                                          |
| 10               | 028 | SD    | Line 1010 Emulator                             |
| 11               | 02C | SD    | Line 1111 Emulator                             |
| 12               | 030 | SD    | (Unassigned, Reserved)                         |
| 13               | 034 | SD    | Coprocessor Protocol Violation                 |
| 14               | 038 | SD    | Format Error                                   |
| 15               | 03C | SD    | Uninitialized Interrupt                        |
| 16               | 040 | SD    | (Unassigned, Reserved)                         |
| Through 23       | 05C | SD    |                                                 |
| 24               | 060 | SD    | Spurious Interrupt                             |
| 25               | 064 | SD    | Level 1 Interrupt Auto Vector                  |
| 26               | 068 | SD    | Level 2 Interrupt Auto Vector                  |
| 27               | 06C | SD    | Level 3 Interrupt Auto Vector                  |
| 28               | 070 | SD    | Level 4 Interrupt Auto Vector                  |
| 29               | 074 | SD    | Level 5 Interrupt Auto Vector                  |
| 30               | 078 | SD    | Level 6 Interrupt Auto Vector                  |
| 31               | 07C | SD    | Level 7 Interrupt Auto Vector                  |
| 32               | 080 | SD    | TRAP #0-15 Instruction Vectors                 |
| Through 47       | 0BC | SD    | (Unassigned, Reserved)                         |
| 48               | 0C0 | SD    |                                                 |
| Through 63       | 0FC | SD    |                                                 |
| 64               | 100 | SD    | User Defined Vectors (192)                     |
| Through 255      | 3FC | SD    |                                                 |

SP = Supervisor Program Space  
SD = Supervisor Data Space

---

## Page 129

As shown in Table 6-2, 192 vectors are reserved for user definition as interrupt vectors and 64 are defined by the processor. However, there is no protection on the first 64 vectors, so that external devices may use vectors reserved for internal purposes at the discretion of the system designer.

## 6.2.2. Exception Stack Frame

Exception processing saves the most volatile portion of the current processor context on the top of the supervisor stack. This context is organized in a format called the exception stack frame. This information always includes the status register, the program counter, and the vector offset used to fetch the vector. The processor also marks the frame with a frame format. The format field allows the RTE instruction to identify what information is on the stack so that it may be properly restored and the stack space deallocated. The general form of the exception stack frame is illustrated in Figure 6-1. Refer to **6.7 MC68020 STACK FRAMES** for a complete list of exception stack frames.

```
| 15 |    | 12 |    | 0 |
|----|----|----|----|---|
| SP |    |    |    |   |
|    |              Status Register               |
|    |              Program Counter               |
|    |___________________________________________|
|    |                 Format                     |
|    |___________________________________________|
|    |              Vector Offset                 |
|    |___________________________________________|
|    |  Additional Processor State Information    |
|    |         (2, 6, 12, or 40 Words, if Needed) |
```

*Figure 6-1. Exception Stack Frame*

## 6.2.3 Exception Types

Exceptions can be generated by either internal or external causes. The externally generated exceptions are interrupts, bus errors, reset, and coprocessor detected errors. Interrupts are requests from peripheral devices for processor action, while the bus error and reset pins are used for access control and processor restart. The internally generated exceptions are caused by instructions, address errors, tracing, or breakpoints. The TRAP, TRAPcc, TRAPV, cpTRAPcc, CHK, CHK2, CALLM, RTM, RTE, and DIV instructions all can generate exceptions as part of their instruction execution. In addition, illegal instructions, address error, privilege violations, and coprocessor protocol violations cause exceptions.

---

## Page 130

# 6.2.4 Exception Processing Sequence

Exception processing occurs in four identifiable steps. During the first step, an internal copy is made of the status register. After the copy is made, the processor state bits in the status register are changed. The S bit is set, putting the processor into the supervisor privilege state. The T1 and T0 bits are cleared, which allows the exception handler to execute unhindered by tracing. For the reset and interrupt exceptions, the interrupt priority mask is also updated.

In the second step, the vector number of the exception is determined. For interrupts, the vector number is obtained by a processor read from CPU space $F, which is defined as an interrupt acknowledge cycle. For coprocessor detected exceptions, the vector number is included in the coprocessor exception primitive response. (Refer to **SECTION 8 COPROCESSOR INTERFACE DESCRIPTION** for a complete discussion of coprocessor exceptions.) For all other exceptions, internal logic provides the vector number. This vector number is then used to generate the address of the exception vector.

For all exceptions other than reset, the third step is to save the current processor context. An exception stack frame is created and filled on the active supervisor stack. Other information may also be stacked, depending on which exception is being processed and the context of the processor prior to the exception. If the exception is an interrupt and the M bit is set, the M bit is cleared, and a second stack frame is created on the interrupt stack.

The last step is the same for all exceptions. The exception vector offset is determined by multiplying the vector number by four. This offset is then added to the contents of the vector base register to determine the memory address of the exception vector. The program counter value (and ISP for the reset exception) is loaded with the value in the exception vector. The instruction at the address given in the exception vector is fetched, and normal instruction decoding and execution is resumed.

# 6.2.5 Multiple Exceptions

The following paragraphs describe the processing that occurs when multiple exceptions arise simultaneously. Exceptions can be grouped according to their characteristics and priority, as shown in Table 6-3.

The priority relationship between two exceptions determines which is processed first if both exceptions occur simultaneously. The term ‘process’ in this context means the execution of the four steps previously defined:

1. Change processing states if needed,
2. Determine exception vector,
3. Save old context, and
4. Load new context, including the first three instruction words at the new program counter location.

'Process' in this context does not include the execution of the routine pointed to by the fetched vector. As soon as the MC68020 has completed processing for an exception, it is then ready to begin execution of the exception handler routine, or begin exception processing for other pending exceptions. Also, a higher priority exception can be processed before the completion of exception processing for lower priority exceptions (for example, before

---

## Page 131

# Table 6-3. Exception Groups

| Group/ Priority | Exception and Relative Priority | Characteristics |
|-----------------|--------------------------------|-----------------|
| 0               | 0.0—Reset                      | Aborts all processing (instruction or exception) and does not save old context. |
| 1               | 1.0—Address Error              | Suspends processing (instruction or exception) and saves internal context. |
|                 | 1.1—Bus Error                  |                 |
| 2               | 2.0—BKPT #n, CALLM, CHK, CHK2, cp Mid-Instruction, Cp Protocol Violation, cpTRAPcc, Divide-by-Zero, RTE, RTM, TRAP #n, TRAPV | Exception processing is part of instruction execution. |
| 3               | 3.0—Illegal Instruction, Line A, Unimplemented Line F, Privilege Violation, cp Pre-Instruction | Exception processing begins before instruction is executed. |
| 4               | 4.0—cp Post-Instruction         | Exception processing begins when current instruction or previous exception processing is completed. |
|                 | 4.1—Trace                       |                 |
|                 | 4.2—Interrupt                   |                 |

0.0 is the highest priority, 4.2 is the lowest.

If a bus error occurs during the processing for a trace exception, the bus error will be processed and handled before the trace exception processing is completed. However, most exceptions cannot occur during exception processing. Furthermore, very few combinations of the exceptions shown in Table 6-3 can be pending simultaneously.

This priority scheme is very important in determining the order in which exception handlers are executed in multiple exception situations. As a general rule, the lower the priority of an exception, the more quickly the handler routine for that exception will be executed. For example, if simultaneous trap, trace, and interrupt exceptions are pending, the trap exception is processed first, followed immediately by exception processing for the trace and then the interrupt. Thus, when the processor finally resumes normal instruction execution, it is in the interrupt handler, which returns to the trace handler, which returns to the trap exception handler. An exception to this rule is the reset exception, which is the highest priority and also the first exception handled, since all other exceptions are cleared by the reset condition.

## 6.3 EXCEPTION PROCESSING: DETAIL

Exceptions have a number of sources, and each exception has characteristics which are unique to it. The following paragraphs detail the sources of exceptions, how each arises, and how each is processed.

### 6.3.1 Reset

The RESET input provides the highest level of exception. The RESET signal provides for system initialization and recovery from catastrophic failure. Any processing in progress at the time of the reset is aborted, and cannot be recovered. The status register is initialized: tracing is disabled (both trace bits are cleared), supervisor interrupt state is entered (the supervisor bit is set and the master bit is cleared), and the processor interrupt priority mask is set to the highest priority level (level seven). The vector base register and cache control register are initialized to zero ($00000000). A vector number is internally generated to reference the reset exception vector at offset zero in the supervisor.

---

## Page 132

# Program Address Space

Program address space (which is two long words instead of the normal one long word). Because no assumptions can be made about the validity of any register contents (in particular the supervisor stack pointer) neither the program counter nor the status register is saved. The address contained in the first long word of the reset exception vector is fetched for use as the initial interrupt stack pointer, and the address in the second long word of the reset exception vector is fetched for use as the initial program counter. Program execution then starts at the address loaded into the program counter.

The reset instruction does not affect any internal registers, but it does assert the RESET line, thus resetting all external devices. This allows software to reset the system to a known state and then continue processing at the next instruction.

## 6.3.2 Address Error

Address error exceptions occur when the processor attempts to prefetch an instruction from an odd address. The affect is much like an internally generated bus error, so that the bus cycle is not executed and the processor begins exception processing. After exception processing commences, the sequence is the same as that for bus error exceptions as described in 6.3.3 Bus Error, except that the vector offset in the stack frame refers to the address error vector. Also, if an address error occurs during the exception processing for a bus error, address error, or reset, the processor is halted.

## 6.3.3 Bus Error

Bus error exceptions occur during a bus cycle when external logic aborts the cycle by asserting the BERR input. If the aborted bus cycle is a data space access, the processor immediately begins exception processing. If the aborted bus cycle is an instruction prefetch, the processor delays taking the exception (the processor will wait until the results of the aborted bus cycle are required for further instruction execution, and then takes the exception).

Exception processing for a bus error follows the usual sequence of steps. The status register is copied, the supervisor state is entered, and tracing is disabled. A vector number is generated to refer to the bus error vector. The vector offset, program counter, and the copy of the status register are then saved on the stack, in addition to information describing the non-user visible internal registers of the processor. This additional information is required to recover from the bus fault, since the processor may be in the middle of executing an instruction when the fault is detected. The saved program counter value is the address of the instruction that was executing at the time the fault was detected. This is not necessarily the instruction that generated the bus cycle, due to the overlapped execution allowed by the processor. The internal state information included in the stack frame contains sufficient information to determine the cause of the bus fault and recover from the error.

For improved efficiency, the MC68020 supports two different bus error stack formats as shown in Figures 6-7 and 6-8. If the bus error occurs mid-instruction, the processor saves its entire state in order to properly continue execution of the instruction after the bus error is corrected. If the bus error is taken as the processor is beginning execution of an instruction, the processor can save a much smaller amount of information.

---

## Page 133

# Instruction Traps

Traps are exceptions caused by instruction execution. They arise either from processor recognition of abnormal conditions during instruction execution, or from use of the specific instructions whose normal behavior is to cause an exception.

Exception processing for traps follows the same steps outlined previously. The status register is copied internally, the supervisor state is entered, and the trace bits are cleared. Thus, if tracing was enabled when the trap causing instruction began execution, a trace exception will be generated by the instruction, but the trap handler routine will not be traced (the trap exception will be processed first, then the trace exception). A vector number is internally generated; for the TRAP #n instruction, part of the vector number comes from the instruction itself. The trap vector offset, the program counter, and the copy of the status register are saved on the supervisor stack. The saved value of the program counter is the address of the instruction after the instruction which generated the trap. For all instruction traps other than TRAP #n, a pointer to the instruction which caused the trap is also saved. Finally, instruction execution commences at the address contained in the exception vector.

Certain instructions are used specifically to generate traps. The TRAP #n instruction always forces an exception, and is useful for implementing system calls for user programs. The TRAPcc, TRAPV, cpTRAPcc, CHK, and CHK2 instructions force an exception if the user program detects a runtime error, which may be an arithmetic overflow or a subscript value out of bounds. The DIVS and DIVU instructions will force an exception if a division operation is attempted with a divisor of zero. The CALLM and RTM instructions will cause a format error if an illegal privilege change is requested or invalid parameters are present in the type or option fields.

# Breakpoints

In order to use the MC68020 in a hardware emulator, it must provide a means of inserting breakpoints into the target code, and then give a clear announcement of when it has reached a breakpoint. For the MC68000 and MC68008, this can be done by inserting an illegal instruction at the breakpoint and detecting when the processor fetches from the illegal instruction exception vector location. Since the vector base register on the MC68010, MC68012, and MC68020 allows arbitrary relocation of the exception vectors, the exception vector address cannot serve as a reliable indicator that the processor is taking the breakpoint. On the MC68010, MC68012, and MC68020, this function is provided by extending the functionality of a set of the illegal instructions, $4A84-$4A8F, to serve as

---

## Page 134

# 6.3.6 Format Error

Just as the processor checks that prefetched instructions are valid, the processor (with the aid of a coprocessor, if needed) also performs some checks of data values for control operations, including the type and option fields of the descriptor for CALLM, the coprocessor save area format for cpRESTORE, and the stack format for RTE and RTM.

The RTE instruction checks the validity of the stack format code, and in the cases of the bus cycle fault formats, the validity of the data to be loaded into the various internal registers. The only data item checked for validity is the version number of the processor that generated the frame. This check ensures that the processor is not making erroneous assumptions about internal state information in the stack frame.

The CALLM and RTM both check the values in the option and type fields in the module descriptor and module stack frame, respectively. If these fields do not contain proper values, or if an illegal access rights change request is detected by an external memory management unit, then an illegal call or return is being requested and is not executed. Refer to APPENDIX D.1 MODULE SUPPORT for more information on the module call/return mechanism.

The cpRESTORE instruction passes the format field of the coprocessor save area to the coprocessor for validation. If the coprocessor does not recognize the format value, it indicates this to the main processor, and the MC68020 will take a format error exception. Refer to 8.15 EXCEPTION PROCESSING for details of coprocessor related exceptions.

If any of these checks determine that the format of the control data is improper, the processor generates a format error exception. This exception saves a short format exception frame, and then continues execution at the address contained in the format exception vector. The stacked program counter is the address of the instruction that detected the format error.

# 6.3.7 Illegal or Unimplemented Instructions

An illegal instruction is any of the word bit patterns which do not correspond to the bit pattern of the first word of a legal MC68020 instruction, or a MOVEC instruction with an undefined register specification field in the first extension word. The word patterns with bits [15:12] equal to 1010 are distinguished as unimplemented instructions, referenced to as A-line opcodes. During instruction execution, when an attempt is made to execute an

---

## Page 135

# Coprocessor Instructions

The word patterns with bits [15:12] equal to 1111 (referred to as F-line opcodes) are used for coprocessor instructions, but may generate an unimplemented instruction exception. When the processor encounters an F-line instruction, it first runs a bus cycle referencing CPU space 2 and addressing one of eight coprocessors. If no coprocessor responds to the bus cycle and the access is terminated with a bus error, the processor will proceed with unimplemented instruction exception processing and fetch the F-line emulator vector. Thus, the function of the coprocessor may be emulated. Refer to **SECTION 8 COPROCESSOR INTERFACE DESCRIPTION** for more details.

Exception processing for illegal and unimplemented instructions is similar to that for traps. After the instruction is fetched and decoded, the processor determines that execution of an illegal or unimplemented instruction is being attempted and starts exception processing before executing the instruction. The status register is copied, the supervisor state is entered, and tracing is disabled. A vector number is generated to refer to the illegal instruction vector, or in the case of unimplemented instructions, to the corresponding emulation vector. The illegal or unimplemented instruction vector offset, current program counter, and copy of the status register are saved on the supervisor stack, with the saved value of the program counter being the address of the illegal or unimplemented instruction. Finally, instruction execution resumes at the address contained in the exception vector.

## 6.3.8 Privilege Violations

In order to provide system security, certain instructions are privileged (see Table 6-4). An attempt to execute one of the privileged instructions while in the user privilege state will cause an exception. Also, a privilege violation may occur if a coprocessor requests a privilege check and the processor is in the user state.

### Table 6-4. Privileged Instructions

| ANDI to SR | MOVEC |
|------------|-------|
| EORI to SR | MOVEcs |
| cpRESTORE  | ORI to SR |
| cpSAVE     | RESET |
| MOVE from SR | RTE |
| MOVE to SR | STOP |
| MOVE USP   | |

Exception processing for privilege violations is similar to that for illegal instructions. After the instruction is fetched and decoded, the processor determines that a privilege violation is being attempted, and the processor starts exception processing before executing the instruction. The status register is copied, the supervisor state is entered, and tracing is disabled. A vector number is generated to reference the privilege violation vector; the privilege violation vector offset, current program counter, and the status register are saved on the supervisor stack. The saved value of the program counter is the address of the privilege violation.

6-12

---

## Page 136

# 6.3.9 Tracing

To aid in program development, the M68000 processors include a facility to allow instruction-by-instruction tracing. The MC68020 also allows tracing of instructions that change program flow. In the trace mode, a trace exception is generated after an instruction is executed, allowing a debugger program to monitor the execution of a program under test.

The trace facility uses the T1 and T0 bits in the supervisor portion of the status register. If both T bits are clear, tracing is disabled, and instruction execution proceeds normally. If the T1 bit is clear and the T0 bit is set at the beginning of the execution of an instruction, and that instruction causes the program counter to be updated in a non-sequential manner, a trace exception will be generated after its execution is completed. Instructions that will be traced in this mode include all branches, jumps, instruction traps, returns, status register manipulations (since the processor must refetch any words that may have been prefetched from the supervisor program space rather than user program space), and coprocessor general instructions that modify the program counter flow. If the T1 bit is set and the T0 bit is clear at the beginning of the execution of any instruction, a trace exception will be generated after the execution of that instruction is completed. See Table 6-5.

| T1 | T0 | Tracing Function                                     |
|----|----|------------------------------------------------------|
| 0  | 0  | No Tracing                                           |
| 0  | 1  | Trace on Change of Flow (BRA, JMP, etc.)             |
| 1  | 0  | Trace on Instruction Execution (Any Instruction)     |
| 1  | 1  | Undefined, Reserved                                  |

In general terms, a trace exception can be viewed as an extension to the function of any instruction. Thus, if a trace exception is generated by an instruction, the execution of that instruction is not complete until the trace exception processing associated with it is completed. If the instruction does not complete execution due to a bus error or address error exception, trace exception processing is deferred until after the execution of the suspended instruction is resumed (by the associated RTE), and the instruction execution is completed normally. If the instruction is executed and an interrupt is pending on completion, the trace exception processing is completed before the interrupt exception processing starts. If, during the execution of the instruction, an exception is forced by that instruction, the forced exception is processed before the trace exception is processed.

If the processor is in the trace mode when an attempt is made to execute an illegal or unimplemented instruction, that instruction will not cause a trace since it is not executed. This is of particular importance to an instruction emulation routine that performs the instruction function, adjusts the stacked program counter to beyond the unimplemented instruction and then returns. Before the return is executed, the status

---

## Page 137

# Trace Exception Processing

The exception processing for a trace starts at the end of normal processing for the traced instruction, and before the start of the next instruction. An internal copy is made of the status register. The transition to supervisor state is made, and the T bits of the status register are cleared, disabling further tracing. A vector number is generated to reference the trace exception vector. The address of the instruction that caused the trace exception, the trace exception vector offset, program counter, and the copy of the status register are saved on the supervisor stack. The saved value of the program counter is the address of the next instruction to be executed. Instruction execution resumes at the address contained in the trace exception vector.

Note that there is one case where tracing affects the normal operation of one instruction. If the STOP instruction begins execution with T1 = 1, an exception will be taken. Upon return from the trace handler routine, execution will continue with the instruction following the STOP, and the processor will never enter the stopped condition.

# 6.3.10 Interrupts

Exception processing can be caused by external devices requesting service through the interrupt mechanism described in **5.2.4.1 INTERRUPT OPERATION**. Interrupt requests arriving at the processor through the IPL0-IPL2 pins do not force immediate exception processing, but may be made pending. Pending interrupts are serviced between instruction execution, at the end of exception processing, or when permitted during coprocessor instructions. If the priority of the requested interrupt is less than or equal to the current interrupt mask level, execution continues with the next instruction and the interrupt request is ignored. (The recognition of level seven is slightly different, as explained below.) If the priority of the requested interrupt is greater than the current interrupt mask level it is made pending and exception processing will begin at the next instruction boundary.

Exception processing for interrupts follows the same steps as previously outlined. First, an internal copy of the status register is made, the privilege state is set to supervisor, tracing is suppressed, and the processor interrupt mask level is set to the level of the interrupt being serviced. The processor fetches a vector number from the interrupting device, classifying the bus cycle as an interrupt acknowledge and displaying the level number of the interrupt being acknowledged on pins A1-A3 of the address bus. If the vector number is not generated by the interrupting device, external logic requests automatic vectoring and the processor internally generates a vector number which is determined by the interrupt level number. However, if external logic indicates a bus error, the interrupt is taken to be spurious, and the generated vector number refers to the spurious interrupt vector.

Once the vector number is obtained, the processor proceeds with the usual exception processing, saving the exception vector offset, program counter, and status register on the supervisor stack. The saved value of the program counter is the address of the instruction which would have been executed had the interrupt not been present. If the interrupt was recognized during the execution of a coprocessor instruction, further internal

---

## Page 138

# Return From Exception

After exception stacking operations have been completed for all pending exceptions, the processor resumes normal instruction execution at the address contained in the vector referenced by the last exception to be processed. Once the exception handler has completed execution, the processor must return to the system context prior to the exception (if possible). The mechanism used to accomplish this return for any exception is the RTE instruction.

When the RTE instruction is executed, the processor examines the stack frame on top of the active supervisor stack to determine if it is a valid frame and what type of context restoration should be performed. The actions taken by the processor for each of the stack frame types is described below. Refer to **6.5 MC68020 STACK FRAMES** for the format of each frame type.

For a normal four word frame, the processor updates the status register and program counter with the data pulled from the stack, increments the stack pointer by eight, and resumes normal instruction execution.

For the throwaway four word stack, the processor reads the status register from the frame, increments the active stack pointer by eight, loads the SR with the previously read value, and then begins RTE processing again. This means that the processor reads a new format word from the stack frame on top of the active stack (which may or may not be the same stack used for the previous operation) and performs the proper operations corresponding to that format. In most cases, the throwaway frame will be on the interrupt stack and when loaded, the S and M bits will be set. Then, there will be a normal four-word frame or a ten-word coprocessor mid-instruction frame on the master stack.

---

## Page 139

However, the second frame may be any format (including another throwaway frame) and may reside on any of the three system stacks.

For the six word stack frame, the status register and program counter are updated from the stack, the active supervisor stack pointer is incremented by twelve, and normal instruction execution resumes.

For the coprocessor mid-instruction stack frame the status register, program counter, instruction address, internal registers, and evaluated effective addresses are pulled from the stack and are restored to the corresponding internal registers, after the stack pointer is incremented by twenty. Then the processor reads from the response register of the coprocessor that generated the exception to determine the next operation to be performed. Refer to **8.15 EXCEPTION PROCESSING** for details of coprocessor related exceptions.

For both the short and long bus cycle fault stack frames, the stack is first checked for validity. In addition to the format value, one word in the frame is checked for a value that indicates whether or not this frame can be used by this processor. If the frame is found to be invalid or inaccessible, a format error or a bus error exception is taken, respectively. Otherwise, the processor reads the entire frame into the proper internal registers, deallocates the proper stack, and resumes normal processing. Once the frame is found to be accessible and the processor begins to read it, a bus error must not occur or the processor will enter the halted state. Refer to **6.4 BUS FAULT RECOVERY** for more information on the behavior of the processor after the frame is read into the internal registers.

If a format error or bus error occurs during the execution of the RTE instruction, either due to any of the errors described above or due to an illegal format code, the processor will create a normal four word or a bus cycle fault stack frame above the frame that it was attempting to use. In this way, the faulty stack frame remains intact and may be examined by the format error or bus error exception handler and repaired, or used by another processor of a different type (e.g., an MC68010, MC68012, or a future M68000 processor) in a multiprocessor system.

## 6.4 BUS FAULT RECOVERY

There are two facets to recovery from a bus cycle fault: recognition of the fault and saving the processor state, and restoring the state at a later time.

A memory fault is indicated to the MC68020 by an address error (generated internally), or by a bus error (generated by external logic, generally by a memory management device or sub-system). The processor state is saved on the supervisor stack as described in **6.3.3 Bus Error**, and the state may be later restored by the RTE instruction as described in **6.3.11 Return From Exception**. The action taken by the processor after the return can be controlled, to some degree, by manipulating the data in the bus fault stack frame as described below.

The MC68020 can have faults occur on either instruction stream or data accesses. Faults on data accesses are taken when the bus cycle is terminated. Faults on instruction stream accesses are delayed until the processor attempts to use the information, if ever, which was not obtained due to the aborted bus cycle. Address error faults occur only on instruction stream accesses, and are taken before the bus cycle is attempted.

| Page Number |
|-------------|
| 6-16        |

---

## Page 140

# 6.4.1 Special Status Word

There are several special registers saved as part of the bus fault exception stack frame information, including the internal special status word (see Figure 6-2). This word is placed in the stack frame, at offset $A, for both the short bus cycle fault format and the long bus cycle fault format. Refer to 6.5.5 Short Bus Cycle Fault Stack Frame and 6.5.6 Long Bus Cycle Fault Stack Frame.

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| FC | FB | RC | RB | 0 | 0 | 0 | DF | RM | RW | SIZ | 0 | FCO-FC2 |

**Figure 6-2. Special Status Word (SSW)**

- **FC** — Fault on Stage C of the Instruction Pipe
- **FB** — Fault on Stage B of the Instruction Pipe
- **RC** — Rerun Flag for Stage C of the Instruction Pipe\*
- **RB** — Rerun Flag for Stage B of the Instruction Pipe\*
- **DF** — Fault/Rerun Flag for Data Cycle\*
- **RM** — Read-Modify-Write on Data Cycle
- **RW** — Read/Write for Data Cycle 1=Read, 0=Write
- **SIZ** — Size Code for Data Cycle
- **FCO-FC2** — Address Space for Data Cycle  
  \*1=Rerun Faulted Bus Cycle  
  0=Do Not Rerun Bus Cycle

The special status word (SSW) information defines whether the fault was on the instruction stream, data stream, or both. Instruction stream faults can occur for two stages of the pipe, the B and C stages. Each stage has a separate fault bit, which indicates that the processor attempted a prefetch for that stage and was unsuccessful. Each stage also has a rerun bit, which controls the processor in its repair of the stage; if the bit is set when the RTE instruction reads the frame, the processor will rerun the previously aborted bus cycle; if the bit is clear, the processor assumes that software repaired the image of that stage. When the SSW is written to the stack frame during exception processing, the RB and/or RC bits will be set if the corresponding fault bit is set, or if a prefetch for the stage is pending, so that the default is to have the processor rerun the bus cycle(s). The address space for instruction stream faults is not presented explicitly, but is the program space for the privilege level indicated in the status register of the stack frame.

If the DF bit of the SSW is set, a data fault has occurred. If the DF bit is set when the processor reads the stack frame, it will rerun the faulted data access; otherwise, it assumes that no data fault occurred, or software has corrected the fault. Other information about the data access, such as read/write, read-modify-write, the size of the operand access, and the address space for the access are present in the SSW. Data and instruction stream faults may be pending simultaneously; thus, the fault handler should be able to handle any combination of the FC, FB, and DF bits.

# 6.4.2 Completing the Bus Cycle(s)

There are two methods of completing faulted bus cycles. The first is to use a software handler to emulate the cycle and the second is to allow the processor to rerun the bus cycle(s) after the cause for the fault has been repaired.

---

## Page 141

# 6.4.2.1 Completing the Bus Cycle(s) via Software

Based on the information saved on the stack, the fault handler routine may emulate the faulted bus cycle in a manner that is transparent to the instruction that caused the fault. For instruction stream faults, there are separate images for the B and C stages of the instruction pipe that may need repair. If the fault indicator for a particular stage is set, the processor has faulted because the fetch of the instruction word was aborted by an address error or a bus error. 

For the short format frame, the address of the stage B word is the value in the program counter plus four, and the address of the stage C word is the value in the program counter plus two. For the long format, the address of the stage B word is given explicitly, and the address of the stage C word is the address of the stage B word minus 2. For each faulted stage, the software handler should fetch the instruction word from the proper address space as indicated by the S bit of the status register in the frame, and write it to the image of the stage in the stack frame. In addition, the handler must clear the rerun bit associated with the stage that it has completed. The fault bits for each stage should not be changed.

For data write operations, the handler must transfer the properly sized data in the image of the data output buffer (DOB) to the location indicated by the fault address in the address space defined by the SSW. For data read operations, the handler must transfer properly sized data from the location indicated by the fault address and address space to the image of the data input buffer (DIB). Byte, word, and 3-byte operands appear right-justified within the 4-byte image of the data buffers. In addition, the software handler must clear the DF bit of the SSW to inform the processor that the faulted data bus cycle has been completed.

In order to emulate a read-modify-write cycle, the exception handler must first determine which instruction, CAS, CAS2, or TAS, caused the fault. This may be accomplished by examining the operation word at the address contained in the stack frame program counter. Then the handler must modify not only the SSW of the stack frame, but also the status register image and the image of any data register(s) required for the CAS and CAS2 instructions (presumably, the user visible registers were saved upon entry to the handler with a MOVEM instruction and are restored later). In other words, the fault handler must emulate the entire instruction, rather than just the faulted bus cycle. This more detailed action is required due to the fact that the processor assumes that the entire read-modify-write operation (which may consist of up to four long word transfers), including condition code computations and register transfers, is completed by the handler if the DF bit is clear and the RM bit is set when the frame is read by an RTE instruction. This is true regardless of whether the fault occurred on the first read cycle, or subsequent read or write cycles of the operation.

After the handler has completed the software emulation, the stack frame and the memory state represent the state of the system after the bus cycle(s) has been successfully completed. Note that the software method must be used for address error faults.

To ensure proper operation of the processor, no modifications to a bus cycle fault stack frame other than those described above should be made.

---

## Page 142

## 6.4.2.2 COMPLETING THE BUS CYCLE(S) VIA RTE.

If it is not necessary to complete the faulted bus cycle via software emulation, the RTE instruction, as the last instruction to be executed in the exception handler routine, is able to complete the faulted bus cycle(s). This is the default case and it is assumed that whatever caused the fault, such as a non-resident page in a virtual memory system, has been repaired or the fault will occur again. If a fault occurs when the RTE instruction attempts to rerun the bus cycle(s), a new stack frame will be created on the supervisor stack after the previous frame is deallocated; and address error or bus error exception processing will start in the normal manner.

## 6.5 MC68020 EXCEPTION STACK FRAMES

The MC68020 generates six different stack frames. These frames consist of the normal four and six word stack frames, the four word throwaway stack frame, the coprocessor mid-instruction exception stack frame, and the short and long bus fault stack frames.

Whenever the MC68020 writes or reads a stack frame, it will use long word operand transfers whenever possible. Thus, if the stack area resides in a 32-bit ported memory and the stack pointer is long word aligned, exception processing performance will be greatly enhanced. Also, the order of the bus cycles used by the processor to write or read a stack frame may not follow the order of the data in the frame.

### 6.5.1 Normal Four Word Stack Frame

This frame (see Figure 6-3) is created by interrupts, format errors, TRAP #n instructions, and instructions, A-line and F-line emulator traps, privilege violations, and coprocessor pre-instruction exceptions. The program counter value is the address of the next instruction to be executed, or the instruction that caused the exception, depending on the exception type.

```
SP  ---------------------------------------------------------------
      |                     Status Register                        |
+$02  ---------------------------------------------------------------
      |                     Program Counter                        |
+$06  ---------------------------------------------------------------
      |   0   |   0   |   0   |     Vector Offset                  |
      ---------------------------------------------------------------

Figure 6-3. Format $0 — Four Word Stack Frame
```

### 6.5.2 Throwaway Four Word Stack Frame

This stack frame (see Figure 6-4) is the throwaway frame that is created on the interrupt stack during exception processing for an interrupt when a transition from the master state to the interrupt state occurs. The program counter value is equal to the value on the normal four word or coprocessor mid-instruction exception stack frame that was created on the master stack.

6-19

---

## Page 143

# Figure 6-4. Format $1 — Throwaway Four Word Stack Frame

|        | Status Register     | 0 |
|--------|---------------------|---|
| SP     |                     |   |
| +$02   | Program Register    |   |
| +$06   | 0    |  0    |  1  | Vector Offset |

## 6.5.3 Normal Six Word Stack Frame

This stack frame (see Figure 6-5) is created by instruction related exceptions which include coprocessor post-instruction exceptions, CHK, CHK2, cpTRAPcc, TRAPV trace, and zero divide. The instruction address value is the address of the instruction that caused the exception. The program counter value is the address of the next instruction to be executed, and the address to which the RTE instruction will return.

# Figure 6-5. Format $2 — Six Word Stack Frame

|        | Status Register     | 0 |
|--------|---------------------|---|
| SP     |                     |   |
| +$02   | Program Counter     |   |
| +$06   | 0    |  0    |  1  | Vector Offset |
| +$08   | Instruction Address |   |

## 6.5.4 Coprocessor Mid-Instruction Exception Stack Frame

This stack frame (see Figure 6-6) is created for three different exceptions, all related to coprocessor operations. The first occurs when the "take mid-instruction exception" primitive is read while processing a coprocessor instruction. The second occurs when the main processor detects a protocol violation during processing of a coprocessor instruction. The third occurs when a "null, come again with interrupts allowed" primitive is received, and the processor detects a pending interrupt. Refer to SECTION 8 COPROCESSOR INTERFACE DESCRIPTION for further details. The program counter value is the address of the next word to be fetched from the instruction stream. The instruction address value is the address of the first word of the instruction that was executing when the exception occurred.

---

## Page 144

# 6.5.5 Short Bus Cycle Fault Stack Frame

This stack frame (see Figure 6-7) is created whenever a bus cycle fault is detected, and the processor recognizes that it is at an instruction boundary and can use this reduced version of the bus fault stack frame. The program counter value is the address of the next instruction to be executed.

## Figure 6.6. Format $9 — Coprocessor Mid-Instruction Exception Stack Frame (10 Words)

| Offset | Description           |
|--------|-----------------------|
| SP     | Status Register       |
| +$02   | Program Counter       |
| +$06   | 1 0 1 | Vector Offset |
| +$08   | Instruction Address   |
| +$0C   | Internal Registers, 4 Words |
| +$12   |                       |

## Figure 6.7. Format $A — Short Bus Cycle Fault Stack Frame (16 Words)

| Offset | Description                   |
|--------|-------------------------------|
| SP     | Status Register               |
| +$02   | Program Counter               |
| +$06   | 1 0 1 0 | Vector Offset       |
| +$08   | Internal Register             |
| +$0A   | Special Status Word           |
| +$0C   | Instruction Pipe Stage C      |
| +$0E   | Instruction Pipe Stage B      |
| +$10   | Data Cycle Fault Address      |
| +$14   | Internal Register             |
| +$16   | Internal Register             |
| +$18   | Data Output Buffer            |
| +$1C   | Internal Register             |
| +$1E   | Internal Register             |

---

## Page 145

# 6.5.6 Long Bus Cycle Fault Stack Frame

This stack frame (see Figure 6-8) is created whenever the processor detects a bus cycle fault and recognizes that it is not on an instruction boundary. The program counter value is the address of the instruction that was executing when the fault occurred (which may not be the instruction that generated the faulted bus cycle).

| Offset | Description                         |
|--------|-------------------------------------|
| SP     | Status Register                     |
| +$02   | Program Counter                     |
| +$06   | Vector Offset (1, 0, 1)             |
| +$08   | Internal Register                   |
| +$0A   | Special Status Word                 |
| +$0C   | Instruction Pipe Stage C            |
| +$0E   | Instruction Pipe Stage B            |
| +$10   | Data Cycle Fault Address            |
| +$14   | Internal Registers, 6 Words         |
| +$1E   |                                     |
| +$20   | Stage B Address                     |
| +$24   | Internal Registers, 2 Words         |
| +$26   |                                     |
| +$28   | Data Output Buffer                  |
| +$2C   | Data Input Buffer                   |
| +$30   | Internal Registers, 20 Words        |
| +$56   |                                     |

*Figure 6-8. Format $B — Long Bus Cycle Fault Stack Frame (44 Words)*

6-22

---

## Page 146

# 6.5.7 Stack Frame Summary

Figure 6-9 shows a summary of the M68000 Family defined stack frames.

| Format    | Frame Type                                |
|-----------|-------------------------------------------|
| 0000      | Short Format (4 Words)                    |
| 0001      | Throwaway (4 Words)                       |
| 0010      | Instruction Exception (6 Words)           |
| 0011-0111 | (Undefined, Reserved)                     |
| 1000      | MC68010 Bus Fault (29 Words)              |
| 1001      | Coprocessor Mid-Instruction (10 Words)    |
| 1010      | MC68020 Short Bus Fault (16 Words)        |
| 1011      | MC68020 Long Bus Fault (44 Words)         |
| 1100-1111 | (Undefined, Reserved)                     |

**Figure 6-9. Stack Frame Format Definitions**

---

## Page 147

I'm sorry, I can't convert the content from the image directly. If you upload a different image, I can take a look.

---

## Page 148

# SECTION 7  
## ON-CHIP CACHE MEMORY

The MC68020 incorporates an on-chip cache memory as a means of improving the performance of the processor. The cache is implemented as a CPU instruction cache and is used to store the instruction stream prefetch accesses from the main memory.

Studies have shown that typical programs spend most of their execution time in a few main routines or tight loops. Therefore, once captured in the high-speed cache, these active code segments can execute directly from the cache. Thus, the processor does not suffer any external memory delays, and the total execution time of the program is significantly improved. The performance is also improved by allowing the MC68020 to make simultaneous accesses to instructions in the internal cache and to data in the external memory.

Another of the major benefits of using the cache is that the processor's external bus activity is greatly reduced. Thus, in a system with more than one bus master (such as a processor and DMA device) or a tightly-coupled multi-processor system, more of the bus bandwidth is available to the alternate bus masters without a major degradation in the performance of the MC68020.

### 7.1 CACHE DESIGN AND OPERATION

The following paragraphs describe the cache design and operation within the MC68020.

#### 7.1.1 On-Chip Cache Organization

The MC68020 on-chip instruction cache is a direct-mapped cache of 64 long word entries. Each cache entry consists of a tag field made up of the upper 24 address bits and the FC2 value, one valid bit and 32 bits (two words) of instruction data. With a tag field of 24 bits, the 4-gigabyte linear address space is partitioned into blocks, each 256 bytes in size.

Figure 7-1 shows a block diagram of the on-chip cache. Whenever an instruction fetch occurs, the cache (if enabled) is first checked to determine if the word required is in the cache. This is achieved by first using the index field (A2-A7) of the access address as an index into the on-chip cache. This selects one of the 64 entries in the cache. Next, the access address bits A8-A31, and FC2 are compared to the tag of the selected entry. If there is a match and the valid bit is set, a cache hit occurs. Address bit A1 is used to select the proper word from the cache entry and the cycle ends. If there is no match, or the valid bit is clear, a cache miss occurs and the instruction is fetched from external memory. This new instruction is automatically written into the cache entry, and the valid bit is set, unless the freeze cache bit has been set (see **7.1.2.3 F—FREEZE CACHE**) in the cache.

---

## Page 149

# MC68020 On-Chip Cache Organization

| F  | F  | F  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  | A  |  
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|  
| C  | C  | C  | 3  | •  | 2  | 2  | 2  | 2  | 2  | 1  | 1  | 1  | 1  | 1  | 1  | 1  | 1  | 1  | 0  | 0  | 0  | 0  | 0  | 0  | 0  |  
| 2  | 1  | 0  | 1  | 3  | 2  | 1  | 0  | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |  

_Figure 7-1. MC68020 On-Chip Cache Organization_

Control register. Since the processor always prefetches instructions externally with long word, aligned bus cycles, both words of the entry will be updated, regardless of which word caused the miss.

**NOTE**  
Data accesses are not cached, regardless of their associated address space.

## 7.1.2 Cache Control

The cache itself is accessible only by the internal MC68020 control unit. The user has no direct method of accessing (read/write) individual entries (tag, data, etc.). To manipulate the cache entries, however, the user does have a set of control functions available in the form of a cache control register which is described below.

### 7.1.2.1 CACHE CONTROL REGISTER

Access to the cache control register (CACR) is provided by means of the Move Control Register (MOVEC) instruction. The MOVEC instruction is a privileged instruction. The CACR is a 32-bit register which is organized as shown in Figure 7-2. The unused bits (including bits [31:8] which are not shown) are always read as zeros.

---

## Page 150

# Cache Control Register

| 31 | 8 | 7 | 0 |
|----|---|---|---|
| 0  | 0 | 0 | C CE F E |

- C = Clear Cache
- CE = Clear Entry
- F = Freeze Cache
- E = Enable Cache

**Figure 7-2. Cache Control Register**

## 7.1.2.2 E—ENABLE CACHE

The cache enable function is necessary for system debug and emulation. This bit allows the designer to operate the processor with the cache disabled. Clearing this bit will disable the cache (force continuous misses, and suppress fills) and force the processor to always access external memory. The cache will remain disabled as long as this bit is cleared. The user must set this bit, which is automatically cleared whenever the processor is reset, to enable the cache.

## 7.1.2.3 F—FREEZE CACHE

The freeze bit keeps the cache enabled, but cache misses are not allowed to replace valid cache data. This bit can be used by emulators to freeze the cache during emulation function execution.

## 7.1.2.4 CE—CLEAR ENTRY

When the clear entry bit is set, the processor takes the address (index field, bits 2-7) in the cache address register (CAAR) and invalidates the associated entry (clears the valid bit) in the cache, regardless of whether or not it provides a hit; i.e., whether the tag field in the cache address register matches the cache tag or not. This function will occur only when a write to the cache control register is performed with the CE bit set. This bit always reads as a zero and the operation is independent of the state of the E or F bits, or the external Cache Disable (CDIS) pin.

## 7.1.2.5 C—CLEAR CACHE

The cache clear bit is used to invalidate all entries in the cache. This function is necessary for operating systems and other software which must clear old data from the cache whenever a context switch is required. The setting of the clear cache bit in the cache control register causes all valid bits in the cache to be cleared, thus invalidating all entries. This function occurs only when a write to the cache control register is performed with the C bit set. This bit always reads as a zero.

# Cache Address Register

The cache address register (CAAR) is a 32-bit register which provides an address for cache control functions (see Figure 7-3). The MC68020 only uses this register for the clear entry (CE) function. Access to the CAAR is provided by the Move Control Register (MOVEC) instruction.

| 31 | 8 | 7 | 2 | 1 | 0 |
|----|---|---|---|---|---|
| Cache Function Address | Index |

**Figure 7-3. Cache Address Register**

---

## Page 151

# 7.3 CACHE DISABLE INPUT

The cache disable input is used to dynamically disable the cache. The input signal on this pin is synchronized before being used to control the internal cache. The cache is disabled on the first cache access after the synchronized CDIS signal is recognized as being asserted. The cache will be re-enabled on the first cache access after the synchronized CDIS signal is recognized as being negated. This pin disables the cache independent of the enable bit in the Cache Control Register and, therefore, can be used by external emulator hardware to force the MC68020 to make all accesses via the external bus.

# 7.4 CACHE INITIALIZATION

During processor reset, the cache is cleared by resetting all of the valid bits. The Cache Control Register (CACR) enable (E) and freeze (F) bits are also cleared.

---

## Page 152

# SECTION 8  
COPROCESSOR INTERFACE DESCRIPTION

This section describes the interface between the MC68020 and a coprocessor, the format of coprocessor instructions, and the communication protocol between the main processor and coprocessor(s). This description is most suited for designers who might implement a coprocessor and interface it to the MC68020; it is not essential for understanding the operation of the MC68020. Motorola coprocessors will automatically perform the necessary dialogue with the MC68020 and present a uniform user interface. The coprocessor will execute Motorola-defined instructions that are described in the respective coprocessor user manuals.

## 8.1 THE COPROCESSOR CONCEPT

The coprocessor interface defined here is a mechanism for extending the instruction set of an M68000 processor. Examples of such extensions are the definition of new data types and special purpose data operations.

This interface is designed to support synchronous (non-concurrent) operation between the main processor and its associated coprocessor. Only those features that are required for this model are included in the coprocessor interface definition. Although features are contained that can support asynchronous (concurrent) extensions of the processor, this coprocessor interface is not designed to provide full support for such extensions.

A coprocessor may be coupled with a main processor which does not have a coprocessor interface such as an MC68000, MC68008, MC68010, or MC68012. This is accomplished by providing instruction sequences that emulate the protocol of the coprocessor interface described in this document.

## 8.2 COPROCESSOR STATES

In the discussions contained in this section, coprocessors are assumed to have distinctive execution states. The following list contains a brief description of the coprocessor states.

| State        | Description                                                                                                                                               |
|--------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------|
| Initialized  | Initialized, reset, or empty; this may include initializing the content of registers to some pre-determined value; ready to begin instruction execution.   |
| Idle-Done    | Idle, not busy, and awaiting new direction from the main processor; results of any previous commands are available to the main processor. Registers may contain operands and/or results of previous operations. |

---

## Page 153

# Idle-Exception
Idle, not busy, but an exception is pending because of a previous operation. Refer to 8.15 EXCEPTION PROCESSING for additional information.

# Busy-Free
Busy, occupied with the current or a previous instruction, and no further service is needed from the main processor.

# Busy-Wait
Busy, executing an instruction, and in need of further service from the main processor to complete this instruction.

# Busy-Service
Busy, occupied, and waiting for some service to be performed by the main processor, will not proceed until requested service is performed. Refer to 8.8 PRIMITIVE SET for descriptions of service requests or primitives.

## 8.3 COPROCESSOR OPERATIONS

The coprocessor operations are based on F-line operation codes (i.e., those instruction words with bits [15:12] = 1111). The F-line code is the first word of a coprocessor instruction, referred to as the operation word. It indicates to the main processor that it must call upon a coprocessor for execution of the instruction. The format of this word is shown in the following illustration.

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | Type | Type Dependent |

Since a system can utilize several coprocessors, the coprocessor identifier (Cp-Id) field indicates which coprocessor is to be selected. Cp-Id’s of 000:101 are reserved by Motorola, with Cp-Id’s of 110 and 111 reserved for user definition. The TYPE field indicates which type of coprocessor operation is selected; i.e., general, branch, conditional, save, or restore.

For all coprocessor instruction types, the main processor communicates with the coprocessor using this general protocol:

a) The main processor initiates the communication by writing some information to a location in the coprocessor interface register address space.  
b) The main processor reads the coprocessor response to that information.  
   1) The response may indicate that the coprocessor is busy, and the main processor should again query the coprocessor. This allows the main processor and coprocessor to synchronize concurrent operations.  
   2) The response may indicate some exception condition; the main processor acknowledges the exception and begins exception processing.  
   3) The response may indicate that the coprocessor needs the main processor to perform some service such as transferring data to or from the coprocessor. The coprocessor may also request that the main processor query the coprocessor again after the service is complete.  
   4) The response may indicate that the main processor is not needed for further processing of the instruction. The communication is terminated, and the main processor is free to begin execution of the next instruction.  

8-2

---

## Page 154

# 8.4 COPROCESSOR BUS DEFINITION

The connection between the main processor and the coprocessor is a simple extension of the M68000 bus interface. The coprocessor is connected as a peripheral to the main processor. The selection of the coprocessor is based on combinations of the function codes and the address bus of the main processor. Figure 8-1 depicts the coprocessor system configuration.

Each coprocessor has a set of registers by which the main processor and coprocessor may communicate. Refer to **8.5 COPROCESSOR INTERFACE REGISTERS** for additional information.

![Figure 8-1. Coprocessor System Configuration](image-link)

## 8.4.1 Use of Signals

The main processor does not require any new dedicated bus signals for connection to a coprocessor. When running a coprocessor bus cycle, the function codes select the CPU space and the CPU space type on A16-A19 specifies a coprocessor access. Address bits A12-A15 contain the coprocessor identifier and A1-A4 contains the location of the coprocessor interface register selected.

## 8.4.2 Timing

The coprocessor bus interface controller must be designed so that it operates asynchronously to the bus interface, since each device on the system bus may have a different clock. For example, a device operating with a fast clock may be addressing a device with a slow clock or no clock. When using synchronous logic, such clock mismatches can not be allowed since an asynchronous signal from a fast device could be negated and then reasserted before a slow peripheral recognizes the negation.

---

## Page 155

## 8.4.3 Interprocessor Transfers

The interprocessor transfers are initiated by the main processor. During the execution of a coprocessor instruction, the main processor may transfer instruction information and data to the associated coprocessor, and may receive data, requests, and status information from the coprocessor. These transfers are based on M68000 bus cycles.

### 8.4.3.1 Processor-to-Coprocessor Transfer (Write)

The main processor-to-coprocessor transfer (Figure 8-2) is based on the M68000 write bus cycle. The main processor executes a write cycle, indicating CPU space 2 on the function codes, and presenting the coprocessor identity on the address bus. After the selected coprocessor has obtained the data from the data bus, it terminates the bus cycle using the proper data size/data transfer acknowledge (DSACKx) encoding.

| Processor                               | Coprocessor                   |
|-----------------------------------------|-------------------------------|
| **Start Transfer**                      |                               |
| 1) Function Codes = CPU Space           | Receive Data                  |
| 2) Address = Coprocessor Identity and Interface Register | 1) Latch Data           |
| 3) Assert R/W as Write                  | 2) Assert DTACK/DSACKx        |
| 4) Assert ECS and CTCs for One-Half Clock|                               |
| 5) Assert Address Strobe (AS)           | **Deselect**                  |
| 6) Place Data on Data Bus               | 1) Negate DTACK/DSACKx        |
| 7) Assert Data Strobe (DS)              | 2) Resume Processing          |
| **Terminate Bus Cycle**                 |                               |
| 1) Negate Address and Data Strobes (AS and DS) |                               |
| 2) Three State Address and Data         |                               |
| **Start Next Cycle**                    |                               |

*Figure 8-2. Processor-to-Coprocessor Transfer*

### 8.4.3.2 Coprocessor-to-Processor Transfer (Read)

The coprocessor to main processor transfer (Figure 8-3) is based on the M68000 read bus cycle. The main processor executes a read cycle, indicating CPU space 2 on the function codes, and presenting the coprocessor identity on the address bus. The selected coprocessor presents the requested data on the data bus and asserts data size/data transfer acknowledge (DSACKx). After the main processor has obtained the data from the data bus, it terminates the bus cycle.

---

## Page 156

# Coprocessor-to-Processor Transfer

## Coprocessor Interface Registers

The main processor and coprocessor communicate via bus cycles in the CPU space. The following paragraphs identify those locations in the CPU space that are used for these interactions. Also, the memory format of coprocessor-related data will be defined. The address structure of these bus cycles is given in Table 8-1.

### Table 8-1. Main Processor Address Encoding

| Address Bits | Value  | Definition/Function                   |
|--------------|--------|---------------------------------------|
| A31:A20      | xxx    | Don't Care                            |
| A19:A16      | 0010   | Coprocessor Operation                 |
| A15:A13      | Cp-Id  | Coprocessor Identity                  |
| A12:A5       | 00..00 | Operation as a Coprocessor            |
| A4:A0        | Cp-Optype | Coprocessor Register              |

During execution of coprocessor instructions, the processor accesses coprocessor interface registers using the coprocessor operation type (optype) selection field (A0-A4), with the coprocessor operation field (A5-A12) equal to zeros. The coprocessor operation field is used to distinguish operations that treat the coprocessor as a peripheral, either for testing or for use in other systems. These address lines (A5-A12) allow a coprocessor to have registers other than those which the main processor uses to execute coprocessor instructions. The coprocessor designer is free to decide which, if any, of these additional address lines to use for register selection.

It is expected that a coprocessor may be used as a peripheral on a main processor that does not have a coprocessor interface. This can be accomplished by using instruction sequences that emulate the protocol of the coprocessor interface.

The coprocessor identity field is taken from the Cp-Id field of the F-line operation word. It should uniquely identify a coprocessor in a system. This field is not necessarily decoded by the coprocessor, but may be externally decoded to provide a chip select function to the coprocessor. This allows multiple coprocessors of the same type in a system, and avoids future conflicts when assigning coprocessor identities.

---

## Page 157

# Coprocessor Address Lines

Since the MC68008 does not support address lines A20-A31 and the MC68000 and MC68010 do not support address lines A24-A31, these address lines may not be used as part of the CPU space coprocessor address decode. When the MC68020 performs a coprocessor access, A20-A31 will always be zero.

Although a coprocessor that allows external decoding of the Cp-Id field can be assigned to any Cp-Id, Motorola products may assume default Cp-Id assignments by either hardware or software conventions. Those Cp-Id defaults that are currently defined are:

- 000 MC68851 Paged Memory Management Unit
- 001 MC68881 Floating Point Coprocessor

Note that the MC68851 PMMU decodes CPU space $2, Cp-Id 0 on chip and thus must be coprocessor 0.

Figure 8-4 shows the address assignment for the coprocessor interface registers. This structure identifies what kind of operation the main processor expects from the coprocessor, and permits additional addresses for use of the coprocessor as a peripheral.

| 31        | 15            | 0           |
|-----------|---------------|-------------|
| Response* |               | Control*    |
| Save*     |               | Restore*    |
| Operation*|               | Command*    |
| (Reserved)| Operand*      | Condition*  |
| Register  |               | (Reserved)  |
| Select    |               |             |
| Instruction Address       |             |
| Operand Address           |             |

*Figure 8-4. Coprocessor Interface Register Map*

The address values shown are those that will be used if the coprocessor is selected as a coprocessor. If it is desired to also be used as a peripheral, other interface registers or locations may be defined and used. A coprocessor must implement the locations indicated with an asterisk ('*') in order to permit each of the instruction types to be implemented. If the coprocessor interface is less than 32 bits in width, the MC68020 will use dynamic bus sizing to make successive accesses to transfer information that is longer than the port size.

The following paragraphs describe the coprocessor interface registers. The register name is followed by the displacement of the register address within the address range of a particular coprocessor. Any address associated with a coprocessor interface register is in the CPU space.

## 8.5.1 Response Register ($00)

This 16-bit read-only register is the means by which the coprocessor requests action of the main processor. Refer to **8.7.1 Response Register: Detail** for further information.

---

## Page 158

# 8.5.2 Control Register ($02)

This 16-bit write-only register is accessed by the main processor to acknowledge a coprocessor exception request, or to abort a coprocessor instruction containing an illegal effective address field.

The main processor writes a mask into the control register. A mask with XA set acknowledges and clears pending exceptions (see 8.8.13 Take Exception and 8.15 EXCEPTION PROCESSING). A mask with AB set directs the coprocessor to abort processing of the current instruction, and to return to the idle state (see Figure 8-5).

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| (Undefined, Reserved) | | | | | | | | | | | | | XA | AB |

*Figure 8-5. Coprocessor Control Register*

# 8.5.3 Save Register ($04)

The main processor reads this 16-bit read-only register to cause the coprocessor to initiate a save operation (see 8.12 COPROCESSOR INTERNAL STATE FRAME). The data supplied by the coprocessor is the format word of its internal state. The main processor will read the save register repeatedly until the coprocessor indicates that it is ready to initiate the save sequence.

# 8.5.4 Restore Register ($06)

The main processor writes to this 16-bit read-write register to cause the coprocessor to immediately suspend any current operation, and prepare to execute a restore operation (see 8.12 COPROCESSOR INTERNAL STATE FRAME). The data supplied by the main processor is the format word of the coprocessor internal state frame.

The coprocessor validates the format word, and the main processor reads the restore register after the write. The format read from the restore register may indicate that the coprocessor does not recognize the written format, that the coprocessor is busy preparing for the restoration, or that the coprocessor is ready for the transfer of the remainder of the state.

# 8.5.5 Operation Word Register ($08)

When the coprocessor operation word is requested by the coprocessor, it is written to this write-only register.

# 8.5.6 Command Word Register ($0A)

This 16-bit write-only register is used only for general type instructions. The main processor initiates the general instruction by writing the command word to the coprocessor command word register.

---

## Page 159

# 8.5.7 Condition Register ($0E)

This 16-bit write-only register is used for the branch and conditional instructions. The main processor writes a word containing the 6-bit condition selection code (see Figure 8-6) that specifies the condition to be evaluated by the coprocessor. All other bits of the transfer are undefined.

```
15 14 13 12 11 10 9 8    | 7 6 5 4 3 2 1 0
-----------------------------------------
| (Undefined, Reserved)  | Condition Selector |
```

**Figure 8-6. Condition Register**

# 8.5.8 Operand Register ($10)

The 32-bit read-write operand register is the register through which the data operands requested by the coprocessor are transferred. If the operand length is less than four bytes, it is transferred and aligned with the most significant bit of the operand register. If the operand length is four bytes or longer, the main processor makes successive accesses to this register, transferring parts of the operand (four bytes per access), until less than four bytes remain. Any remaining part is then transferred, aligned with the most significant bits of the operand register. Figure 8-7 gives examples of some operand alignments.

```
31                 24 23                 16 15                 8 7                  0
-------------------------------------------------------------------------------------
| Byte            | No Transfer                               |                      
-------------------------------------------------------------------------------------
|                 | Word              | No Transfer                              |  
-------------------------------------------------------------------------------------
|                                Long                                             |   
-------------------------------------------------------------------------------------
|                               Ten —                                             |
-------------------------------------------------------------------------------------
| Byte            |                                             |                  
-------------------------------------------------------------------------------------
| Operand                 | No Transfer                                           |
```

**Figure 8-7. Coprocessor Operand Register Alignments**

# 8.5.9 Register Selector ($14)

This 16-bit read-only register is read by the main processor only upon request of the coprocessor. This register provides control register selection for the “transfer main processor control register” primitive, is used to count and select the registers for the “transfer multiple main processor registers” primitive, and is used to count the number of coprocessor registers involved in the “transfer multiple coprocessor register” primitive.

# 8.5.10 Instruction Address Register ($18)

This 32-bit read-write register is used as the source or destination of the instruction address, when a coprocessor primitive requests such a transfer. The storage of the instruction address is provided to facilitate operation of trace and/or exception-handling software in systems with coprocessors that implement asynchronous (concurrent) instructions. Thus, not all coprocessors implement this register. The coprocessor may never need this information of its own accord. If provided, the coprocessor should keep this register updated as required.

---

## Page 160

# 8.5.11 Operand Address Register ($1C)

This 32-bit read-write register is used as the source or destination of address operands that are to be transferred. The effective address modes must not be program counter relative; that is, the effective addresses should be in the data space. The operand address register is accessed when requested by a coprocessor primitive.

# 8.6 COPROCESSOR INSTRUCTIONS

The following paragraphs describe the coprocessor instruction formats.

## 8.6.1 General Instruction

Figure 8-8 illustrates the coprocessor general instruction format. Any extension words defined by the effective address field of the operation word or the coprocessor command word follow the coprocessor command word.

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0  | 0  | 0  | Effective Address           |

**Coprocessor Command** 

**Optional Effective Address or Coprocessor Defined Extension Word**

*Figure 8-8. Coprocessor General Instruction Format*

The general instruction form is used to describe most coprocessor instructions and is defined, for the most part, by the coprocessor. The general instruction includes at least one extension word that contains the coprocessor command. This word, referred to as the command word, is written to the coprocessor to initiate the coprocessor instruction.

If the instruction requires an effective address for an operand to be fetched or stored, the effective address field contains the information required to access the operand. The effective address encoding is the same as that used by all M68000 instructions. If no operand is to be fetched or stored, then the information contained in the effective address field is ignored. Additional effective addresses may be encoded in the command word or extension words at the discretion of the coprocessor designer; however, the coprocessor must perform the address calculations for those additional effective addresses.

## 8.6.2 Conditional Instructions

The following instructions are directly supported by the coprocessor interface to guarantee uniform treatment of condition codes by all processors and coprocessors. The conditional test instructions uniformly present a 6-bit condition selector to the coprocessor for evaluation. The main processor makes no direct interpretation of the condition selector, because the coprocessor will evaluate the selected condition and return a true/false indication to the main processor.

For the conditional instructions, a coprocessor may define further instruction information, in the form of extension words, which is required for it to fully evaluate a condition. In such cases, when the main processor first reads the coprocessor response register, a

---

## Page 161

# 8.6.2.1 BRANCH INSTRUCTIONS

Figures 8-9 and 8-10 illustrate the word branch and long branch instruction formats, respectively. If other extension words are required, such as further coprocessor parameters, they follow the operation word and precede the displacement word(s).

```
| 15  | 14  | 13  | 12  | 11  | 10  | 9   | 8   | 7  | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|-----|-----|-----|-----|-----|-----|-----|-----|----|---|---|---|---|---|---|---|
| 1   | 1   | 1   | 1   | Cp-Id | 0   | 1  | 0  | Condition Selector                  |
| Optional, Coprocessor Defined Extension Words | Displacement                      |
```
**Figure 8-9. Coprocessor Word Branch Instruction Format**

```
| 15  | 14  | 13  | 12  | 11  | 10  | 9   | 8   | 7  | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|-----|-----|-----|-----|-----|-----|-----|-----|----|---|---|---|---|---|---|---|
| 1   | 1   | 1   | 1   | Cp-Id | 0   | 1  | 1  | Condition Selector                  |
| Optional, Coprocessor Defined Extension Words | Displacement — High                  |
| Displacement — Low                                                               |
```
**Figure 8-10. Coprocessor Long Branch Instruction Format**

In each of these instructions, the main processor writes the condition selector to the coprocessor for evaluation. The main processor then interrogates the coprocessor response register for the value of the condition. If the coprocessor response indicates that the condition is true, then the displacement is added to the current program counter and program execution continues at the new program counter location. The value of the program counter is the address of the displacement words(s). If the condition is false, program execution continues at the first word past the displacement extension word(s). The displacement is a two’s complement integer in the extension word(s) and may be either a 16-bit word that will be sign extended, or a 32-bit long word.

# 8.6.2.2 CONDITIONAL TYPE INSTRUCTIONS

Three other conditional instructions are available: set conditionally (cpScc), decrement-and-branch conditionally (cpDBcc), and trap conditionally (cpTRAPcc). Figures 8-11, 8-12, and 8-13 illustrate these formats. If extension words are required, such as further coprocessor parameters, they follow the condition word. For the set conditionally form, the effective address extension words are the last words of the instruction. For the decrement-and-branch conditionally and trap conditionally forms, the displacement or operand word(s) are the last words of the instruction.

---

## Page 162

# Coprocessor Instruction Formats

## Figure 8-11. Coprocessor Set Conditionally Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0  | 0  | 1  | Effective Address |
| (Reserved) | Condition Selector |
| Optional Effective Address or Coprocessor Defined Extension Words |

## Figure 8-12. Coprocessor Decrement-and-Branch Conditionally Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0  | 0  | 0  | 1  | 0  | 0  | 1  | Register |
| (Reserved) | Condition Selector |
| Optional Coprocessor Defined Extension Words |
| Displacement |

## Figure 8-13. Coprocessor Trap Conditionally Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0  | 0  | 1  | 1  | 1  | 1  | 1  | 1  | OpMode |
| (Reserved) | Condition Selector |
| Optional Coprocessor Defined Extension Words |
| Optional Word or Long Word Operand |

The type field is the same for all conditionals, and the first extension word of the conditional instruction contains the condition to be evaluated. The main processor writes the condition to the coprocessor for evaluation, and interrogates the coprocessor response register to determine if the condition is true or false.

For the coprocessor set conditionally instruction (cpScc), the effective address is evaluated by the main processor to determine the location of the byte to be modified. If the coprocessor indicates that the condition is satisfied, then the location byte is set true (all ones); otherwise, that byte is set false (all zeros). Only alterable data addressing modes are allowed for the cpSETcc instruction.

If the condition is true for the decrement and branch conditionally instruction (cpDBcc), no operation is performed and execution continues with the next instruction. If the condition is false, the low-order 16 bits of the selected data register are decremented by one. If the result is minus one, the counter is exhausted and execution continues with the next instruction. If the counter is not exhausted, execution continues at the location whose address is the sum of the program counter and the sign-extended 16-bit displacement. The value of the program counter is the address of the displacement words.

For the trap conditionally instruction (cpTRAPcc), a trap is taken if the condition is satisfied. Otherwise, execution continues with the next instruction. The opmode field selects the number of displacement words. If opmode = 010, the instruction has a word displacement; if opmode = 011, the instruction has a long word displacement; and if opmode = 100, the instruction has no displacement. The trap on condition operand has no meaning to the main processor and is defined by the user.

---

## Page 163

# 8.6.3 System Control Instructions

The following paragraphs describe the two instruction types which allow system control and management of coprocessors. They are used for operating system task context switching procedures, and permit switching of a coprocessor context between instructions, between primitives, or between operand transfer cycles. These instructions may be used whether the coprocessor is idle, or is executing a previous coprocessor instruction. These instructions are appropriate even when the main processor has had a virtual memory fault while processing a coprocessor service request. Both instructions are privileged.

## 8.6.3.1 COPROCESSOR SAVE INSTRUCTION

Figure 8-14 illustrates the format for the coprocessor save instruction. Any effective address extension words follow the operation word. No other extension words for the save type instruction are allowed.

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id  | 1  | 0  | 0  | Effective Address |

Effective Address Extension Words (If Any, 1-5 Words)

**Figure 8-14. Coprocessor Save Instruction Format**

This instruction is used by an operating system to save the context of a coprocessor, possibly both the user-visible and the user-invisible state. If data movement instructions that allow saving of the visible state are implemented in the general type instructions, the save type instruction may save only the invisible state. This would require the operating system to save the invisible state via the save instruction and then to save the visible state via the data movement instructions; however, this may reduce interrupt latency since the save instruction may not be interrupted, while the general instruction may be interrupted. Also, by separating the context transfer operation into two instructions, the time from one instruction boundary to the next is reduced.

Save is a privileged instruction with only the alterable control or pre-decrement addressing modes allowed. To the coprocessor, the save instruction may be initiated on any bus cycle. The main processor initiates a save instruction by reading an internal state format word from the coprocessor. This action indicates to the coprocessor that it must immediately suspend its current operation and save its internal state. The format word, together with other internal state information read from the coprocessor, is saved at the effective address location. When the save operation is complete, the coprocessor is in the idle-done state.

## 8.6.3.2 COPROCESSOR RESTORE INSTRUCTION

Figure 8-15 illustrates the format for the coprocessor restore instruction. Any effective address extension words follow the operation word. No other extension words for the restore type instruction are allowed.

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id  | 1  | 0  | 1  | Effective Address |

Effective Address Extension Words (If Any, 1-5 Words)

**Figure 8-15. Coprocessor Restore Instruction Format**

---

## Page 164

This instruction is used by an operating system to restore the context of a coprocessor, possibly both the user-visible and the user-invisible state. If data movement instructions that allow restoring of the visible state are implemented in the general type instructions, the restore type instruction may restore only the invisible state. This would require the operating system to restore the visible state via the data movement instructions and then to restore the invisible state via the restore instruction; however, this may reduce interrupt latency for the reasons cited above in the save instruction description. Additional information is found in **8.12 COPROCESSOR INTERNAL STATE FRAME**.

Restore is a privileged instruction, with only the control or post-increment addressing modes allowed. To the coprocessor, the restore operation may be initiated on any instruction by reading an internal state format word from the effective address location and writing it to the coprocessor. This action indicates to the coprocessor that regardless of its current state of operation, the coprocessor must immediately load a different context. The main processor asks the coprocessor to validate the format, and if the coprocessor does not recognize the format, the main processor takes a format error exception and the coprocessor goes to the idle-done state. If the format is validated, the main processor transfers the remainder of the internal state information from the effective address location to the coprocessor, and the coprocessor then assumes the state indicated by the previous context. The main processor does not read the response register at the end of the restore operation, since any suspended dialog will be resumed later by an RTE instruction.

### 8.7 PRIMITIVES/RESPONSE

The general and conditional instructions are initiated by the main processor by writing to the command or condition registers. This is followed by a read of the response register. The response register is the means by which the coprocessor sends requests and control information to the main processor. The content of the coprocessor response register is, in effect, a primitive instruction to the main processor. The coprocessor places its primitive on the data bus and asserts DSACKx or DTACK. The main processor "executes" this primitive to provide the services required by the coprocessor for performing the coprocessor command. Refer to Table 8-2 for a listing of the M68000 coprocessor primitive command set.

---

## Page 165

# Table 8.2. M68000 Coprocessor Primitive Command Set

| Processor Synchronization                                                     |
|------------------------------------------------------------------------------|
| Busy from Previous Instruction                                                |
| Busy with Current Instruction                                                 |
| Proceed with Next Instruction, If No Trace                                    |
| Proceed with Next Instruction, If Trace Enabled                               |
| Proceed with Execution, Condition True/False                                  |
| Instruction Manipulation                                                      |
| Transfer Operation Word                                                       |
| Transfer Words from Instruction Stream                                        |
| Exception Handling                                                            |
| Take Privilege Violation if S-Bit Not Set                                     |
| Take Pre-Instruction Exception                                                |
| Take Mid-Instruction Exception                                                |
| Take Post-Instruction Exception                                               |
| General Operand Transfer                                                      |
| Evaluate and Pass <ea>                                                        |
| Evaluate <ea> and Transfer Data                                               |
| Write to Previously Evaluated <ea>                                            |
| Take Address and Transfer Data                                                |
| Transfer to/from Top of Stack                                                 |
| Register Transfer                                                             |
| Transfer CPU Register                                                         |
| Transfer CPU Control Register                                                 |
| Transfer Multiple CPU Registers                                               |
| Transfer Multiple Coprocessor Registers                                       |
| Transfer CPU SR and/or PC                                                     |

## 8.7.1 Response Register: Detail

The structure of the response register is shown in Figure 8-16.

```
15 14      13 12 11 10 9  8   7  6  5  4  3  2  1  0
CA  | PC  | Function | Parameter
```

**Figure 8-16. Coprocessor Response Register**

The come-again (CA) bit may be set in addition to other requests as detailed in the individual description of each primitive. When the CA bit is set, the main processor executes the function requested, and then reads the coprocessor response register again to receive another primitive. If the CA bit is not set, the coprocessor is no longer tightly coupled to the main processor and no further services are needed from the main processor. The coprocessor completes any remaining work on the current instruction, and the main processor may begin the execution of the next instruction.

The pass program counter (PC) bit may be set in addition to other requests as detailed in the individual description of each primitive. When the PC bit is set, the main processor program counter is written to the coprocessor instruction address register before the function requested is executed. The program counter is passed even if a protocol violation or illegal instruction is detected. The value of the program counter is the address of the F-line instruction operation word. This is typically included in the first primitive response, in any series of responses to a command, to allow updating of the instruction address register for exception handling purposes.

---

## Page 166

# 8.7.2 Instruction Scanning

The main processor contains a program counter register which indicates the location of the operand word of the current instruction. There is also a register that sequentially addresses the extension words that comprise the instruction stream as the instruction is scanned. Thus, this register is referred to as the scanPC. The scanPC always points to the next word to be used from the instruction stream. The scanPC, at the end of an instruction, is transferred to the program counter for use by the next instruction.

The value of the scanPC, at the time the first primitive is read, is dependent on the coprocessor instruction type. For the general instruction, the initial scanPC points to the word after the coprocessor command word. For the branch instructions, the initial scanPC points to the word after the operation word. For the conditional instructions, the scanPC points to the word after the condition selector word.

If in processing a general instruction, a primitive requests the transfer of the effective address operand, and the effective addressing mode is immediate, the length must be one or even and the transfer can only be main processor to coprocessor. If the operand length is one, the immediate extension word that the scanPC references has the format illustrated in Figure 8-17, and the scanPC is incremented by two after the transfer. If the operand length is greater than one, the extension word(s) referenced by the scanPC have the format illustrated in Figure 8-18, and the scanPC is advanced by the number of bytes in the length field of the primitive.

```
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
|         (Must be Zero)          |             Byte Data              |

Figure 8-17. Format of Single Byte Immediate Operand
```

```
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
|                 First Byte                 |                Second Byte               |
|            Next to Last Byte               |                 Last Byte                |

Figure 8-18. Format of Multi-Byte Immediate Operand
```

If in processing a general type instruction, a primitive requests the transfer of the effective address operand, and if a previous primitive caused the scanPC to be advanced, then the effective address extension words follow the previously requested data in the instruction stream as shown in Figure 8-19. The coprocessor may require additional information after the effective address is calculated, in which case additional extension words follow the effective address extension.

8-15

---

## Page 167

# Extension Word Order in General Instruction

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| Operation Word |
| Command Word |
| Coprocessor Parameters (If Any) |
| Effective Address Extension Words (If Any) |
| Further Coprocessor Parameters (If Any) |

_Figure 8-19. Extension Word Order in General Instruction_

If the main processor status register or scanPC is changed by the transfer status register and scanPC primitive (see **8.8.13 Transfer Status Register and Program Counter**), the main processor refetches any instruction words prefetched (but not used) from the instruction stream beyond the address contained in the scanPC before the transfer. Also, a trace exception will be made pending if tracing on program flow change is enabled (T1/T0 = 01).

## 8.8 PRIMITIVE SET

The legal responses for a coprocessor are listed in the following paragraphs. Any response that the main processor does not recognize causes a protocol violation exception (see **8.15 EXCEPTION PROCESSING**) to allow emulation of unimplemented primitives.

### 8.8.1 Busy

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | PC | 1 | 0 | 0 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

This primitive informs the main processor that the coprocessor is working on a previous coprocessor instruction. It is allowed for any general, branch, or conditional type instruction. The CA bit is ignored for this primitive. If the PC bit is set, the program counter is passed to the coprocessor.

When this primitive is received, the main processor checks for interrupts and then reinitiates the instruction communication. This response is required for coprocessors that cannot buffer or capture a new command while completing execution of a current command.

This primitive should only be returned when no destructive primitive has been returned during the dialog for the current instruction. In other words, this response is only used when the dialog for one instruction has ended and the main processor is attempting to initiate a new instruction before the coprocessor has completed processing for the last instruction. A destructive primitive is any that may have altered any visible main processor or coprocessor register or status; the scanPC is not considered a visible register.

In the special case where the F-line instruction is initiated through a breakpoint instruction, the busy primitive is returned, and an interrupt is pending, then the breakpoint cycle is rerun after exception processing and handling for the interrupt has been completed.

8-16

---

## Page 168

# 8.8.2 Null (No Operands)

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| CA | PC | 0  | 0  | 1  | 0  | 0  | IA | 0  | 0  | 0  | 0  | 0  | 0  | PF | TF |

This primitive is allowed with general, branch, or conditional commands. PC and CA are allowed, and are processed as described in 8.7.1 Response Register: Detail. If both the CA and interrupts allowed (IA) bits are set, the main processor may process any interrupts which are pending and then return to reread the response register. The IA bit is ignored if CA = 0. Any null primitive with CA = 0 is referred to as a null-done response.

The PC, CA, and IA related operations are performed for either general, branch, or conditional type instructions. For the general type instruction, no other operations are performed. For the branch or conditional type instruction, the null-done response terminates a branch or conditional type instruction. The instruction is executed depending on the true/false (TF) bit, with TF = 0 meaning the condition is false and TF = 1 meaning the condition is true.

The processing finished (PF) bit is a status bit which indicates whether the coprocessor has finished its processing for the current or previous instruction. Any null primitive with PF = 1 is referred to as null-release response. In order to provide for sequential operations during tracing, it is necessary for the coprocessor to signal both the end of communications and the end of coprocessor execution. Any primitive with CA = 0 indicates the end of communication. If the main processor is not in trace mode, it is free to execute the next instruction. If the main processor is in trace mode, it must reread the response register until the coprocessor indicates that it has finished processing the instruction by setting PF = 1. See 8.16.3 Trace for details on instruction tracing.

If the coprocessor is in either the idle-done or idle-exception state, reading the response register before writing the command or condition register should result in a null-release response. There is an implied release in the null-done response for branch and conditional type instructions.

If the CA bit is set, this primitive informs the main processor that the coprocessor is working on the current or a previous coprocessor command. This response may thus be used as an "occupied" response by coprocessors which contain a buffer for holding new commands while completing execution of a previous instruction. Those which do not buffer commands must return the busy primitive to cause the reinitiation of the instruction.

# 8.8.3 Transfer Operation Word

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| CA | PC | 0  | 0  | 0  | 1  | 1  | 1  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  |

The coprocessor F-line operation word is transferred to the coprocessor operation word register. This primitive is allowed in general, branch, and conditional instructions. The PC and CA bits are allowed and are processed as described in 8.7.1 Response Register: Detail. This transfer has no effect on the scanPC.

---

## Page 169

# 8.8.4 Transfer Instruction Stream

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 1  | 1  | 1 | 1 | 1 | Length |

Data from the instruction stream is transferred to the coprocessor. This primitive is allowed in general, branch, or conditional instructions. The PC and CA bits are allowed and are processed as described in **8.7.1 Response Register: Detail**.

The indicated number of bytes from the instruction stream beginning at the scanPC are transferred to the coprocessor operand register. The MC68020 allows only even byte counts; odd byte counts cause a protocol violation. The scanPC is advanced by the number of bytes transferred.

# 8.8.5 Supervisor Check

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

This primitive allows the coprocessor to check the supervisor state of the main processor. The primitive is allowed with general, branch, or conditional instructions. The PC and CA are allowed and are processed as described in **8.7.1 Response Register: Detail**.

If the main processor is not in the supervisor state, an abort is written to the coprocessor control register, and the main processor takes a privilege violation exception. If a privilege violation occurs, the CA bit has no effect.

# 8.8.6 Take Exception

The following primitives allow a coprocessor to force the main processor to take an exception. The PC bit is valid, and the CA bit is ignored for each of these primitives. The main processor acknowledges and clears all exceptions by writing a one to the XA bit of the coprocessor control register (see **8.5.2 Control Register**). After the main processor acknowledges the exception request, it begins exception processing using the vector number specified in the primitive. The difference between the three requests involves how the main processor returns from the exception. The different requests also require various amounts of state information to be stacked.

Motorola coprocessors always return the F-line emulation vector number, not an illegal instruction vector, when an invalid command is received. Likewise, the main processor always causes an F-line emulator exception when it discovers an illegal coprocessor instruction.

## 8.8.6.1 TAKE PRE-INSTRUCTION EXCEPTION

This primitive is used to signal an exception that should be recognized before an instruction begins processing. This primitive should not be given after a destructive primitive has been given (see **8.8.1 Busy**). The saved state allows the exception handler to return and have the main processor reinitiate the coprocessor instruction that generated the exception.

---

## Page 170

# Pre-Instruction Exception

A pre-instruction exception indicates that the coprocessor instruction, which is to be started, has been terminated for exception processing. The causes for this exception can include an illegal command word, a previous coprocessor instruction terminated with an exception, or an exception detected in the current instruction before starting execution.

A four-word state is saved by the MC68020. It consists of the main processor status register, the program counter (pointing to the current instruction), and the vector offset provided by the coprocessor. Refer to Figure 8-20.

```
15                                           0
┌───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┐
│ 0 │ PC│ 0 │ 1 │ 1 │ 1 │ 0 │ 0 │ 0 │ 0 │   Vector Number   │
└───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┘
```

```
                 15                                           0
──────────────────────────────────────────────────
SP                 Status Register                                  
+ $02        ──────────────────────────────────────────────
                 Program Counter                                   
+ $06        ──────────────────────────────────────────────
                 Vector Offset                                        
──────────────────────────────────────────────────
```
*Figure 8-20. Coprocessor Pre-Instruction Exception Stack Format*

## 8.8.6.2 Take Mid-Instruction Exception

This primitive indicates that communication between the coprocessor and main processor is to be broken off and resumed later. The saved state allows the exception handler to return and have the main processor continue the coprocessor instruction where the exception was requested, by reading the coprocessor response register.

```
15                                           0
┌───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┬───┐
│ 0 │ PC│ 0 │ 1 │ 1 │ 1 │ 0 │ 0 │ 1 │ 0 │   Vector Number   │
└───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┴───┘
```

This primitive can be used by a coprocessor to signal the main processor that the coprocessor has encountered invalid or erroneous data, and that it requires software handling before the coprocessor can proceed with the current instruction.

A ten-word state is saved by the MC68020. The saved state includes the status register, the scanPC, the vector offset, the program counter (pointing to the current instruction), and several internal registers. See Figure 8-21.

```
                 15                                           0
──────────────────────────────────────────────────
SP                 Status Register                                  
+ $02        ──────────────────────────────────────────────
                 ScanPC                                                   
+ $06        ──────────────────────────────────────────────
 1 0 0 1     Vector Offset                                        
+ $08        ──────────────────────────────────────────────
                 Program Counter                                   
+ $0C        ──────────────────────────────────────────────
                 Internal Registers,                                             
+ $12         4 Words                                               
──────────────────────────────────────────────────
```
*Figure 8-21. Coprocessor Mid-Instruction Exception Stack Frame*

8-19

---

## Page 171

# 8.8.6.3 TAKE POST-INSTRUCTION EXCEPTION

A post-instruction exception occurs at the end of a coprocessor instruction, terminating coprocessor activity, before a null-done response. The main processor assumes that the instruction is complete or aborted. The saved state allows the exception handler to return and have the main processor begin execution of the next instruction after the coprocessor instruction which generated the exception.

```
15   14 13 12 11 10 9 8  7 6 5 4 3 2 1 0
| 0  PC 0 1 1 1  1 1 0 | Vector Number |
```

A six-word state is saved. It consists of the address of the current instruction, the vector offset provided by the coprocessor, the address of the next instruction (the program counter), and the main processor status register. See Figure 8-22.

```
15                                 0
|-----------------------------------| Status Register
+ $02
|-----------------------------------| Program Counter
+ $06
| 0 0 1 0 |----------------------------| Vector Offset
+ $0A
|-----------------------------------| Instruction Address
```

Figure 8-22. Coprocessor Post-Instruction Exception Stack Frame

# 8.8.7 Evaluate and Transfer Effective Address

```
15   14 13 12 11 10 9 8  7 6 5 4 3 2 1 0
| CA PC 0 0 1 0 0 1 0 0 0 0 0 0 0 0 0 0 |
```

This primitive is only allowed with the general instruction. The PC and CA bits are allowed and are processed as described in **8.7.1 Response Register Detail**. The effective address specified by the operation word is evaluated, and its value transferred to the coprocessor operand address register. Any extension words required for the address calculation are at the current scanPC address. Only alterable control addressing modes are allowed. Any other addressing modes cause an F-line exception to be taken.

# 8.8.8 Evaluate Effective Address and Transfer Data

```
15   14 13 12 11 10 9 8  7 6 5 4 3 2 1 0
| CA PC dr 1 0 | Valid EA | Length |
```

This primitive is allowed only with the general instruction. The PC and CA bits are allowed, and are processed as detailed in **8.7.1 Response Register: Detail**.

The effective address that is to be evaluated is specified in the operation word, and any required extension words are at the current scanPC address. If the pre-decrement or post-increment addressing mode is used, the address register will be decremented or incremented by the size of each operand part transfer, before or after the transfer, until length has been exhausted.

---

## Page 172

# Operand Register and Data Transfer

The direction (dr) bit indicates the direction of data transfer between the effective address location and the operand register of the coprocessor. If dr = 0, the operand is transferred from the effective address location to the coprocessor. If dr = 1, the operand is transferred from the coprocessor to the effective address location.

The number of bytes transferred to or from an effective address location is indicated in the length field. A length of zero for a register direct effective address causes a protocol violation. If the effective address is a main processor register (register direct), then only lengths of one, two, or four bytes are legal, and other lengths cause a protocol violation. If the effective addressing mode is immediate, the length must be one or even and the transfer can only be effective address to coprocessor. If the effective addressing mode is immediate and the length is odd and greater than one or if the direction is coprocessor to effective address, a protocol violation occurs. If the effective address is a memory location, any length is legal including odd. If the effective address mode is pre-decrement or post-increment with A7 as the specified register and the length is odd, the first or last transfers, respectively, will cause the stack pointer to be decremented or incremented by one more than the required operand size in order to keep the stack word aligned. Refer to 8.6.8 Operand Register ($10) for detailed information on operand register transfers.

The valid EA field may specify various classes of addressing modes with the encodings shown in Table 8-3. If the effective address in the operation word is not of the specified class, then an abort is written to the coprocessor control register and an F-line emulator trap is taken. The addressing categories below are as defined for all M68000 Family processors.

## Table 8-3. Coprocessor Valid Effective Address Codes

| Code | Addressing Mode                      |
|------|--------------------------------------|
| 000  | Control Alterable                    |
| 001  | Data Alterable                       |
| 010  | Memory Alterable                     |
| 011  | Alterable                            |
| 100  | Control                              |
| 101  | Data                                 |
| 110  | Memory                               |
| 111  | Any Effective Address (No Restriction) |

Note that each time this primitive is issued within an instruction dialog, the effective address calculation is repeated with the current address and data register contents and any register modifications (i.e., pre-decrement or post-increment) are carried out as part of the primitive service operation.

## 8.8.9 Write to Previously Evaluated Effective Address

```
15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0
-------------------------------------------------------
CA | PC | 1  | 0  | 0  | 0  | 0  | 0  |    Length       |
```

This primitive writes data from the operand register to the previously evaluated effective address. This primitive is allowed with only the general instruction. The PC and CA are allowed. 

Only alterable addressing modes should be written, although the MC68020 provides no checking of the addressing mode. If the previously evaluated effective addressing mode...

---

## Page 173

# 8.8.10 Take Address and Transfer Data

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0 | 0 | 1 | 1 | 0 | 1 | Length |

This primitive is permitted with general, branch, and conditional type instructions. The main processor reads from the coprocessor operand address register the address of a memory operand. Then an operand is transferred between that location and the coprocessor operand register. The PC and CA bits are allowed and are processed as described in **8.7.1 Response Register: Detail**. The number of bytes in the block is specified by the length field.

The direction of data transfer is specified by the dr bit. If dr = 0, data is transferred from the address location to the coprocessor. If dr = 1, the transfer is from the coprocessor to the address location. Refer to **8.6.8 Operand Register ($10)** for detailed information on operand register transfers.

# 8.8.11 Transfer To/From Top of Stack

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0 | 1 | 1 | 1 | 1 | 0 | Length |

This primitive allows operands to be pushed onto or popped from the active system stack, with an operand length of one, two, or four bytes. Other lengths cause a protocol violation to occur. This primitive is allowed for general, branch, and conditional instructions. The PC and CA bits are allowed and are processed as described in **8.7.1 Response Register: Detail**. The stack pointer is modified appropriately for the push or pull; however, if the length is one, the stack pointer will be decremented or incremented by two in order to keep the stack word aligned. The stack data is transferred through the operand register. If dr = 0, the stack data is transferred to the coprocessor, and if dr = 1, the coprocessor data is transferred to the stack.

8-22

---

## Page 174

# 8.8.12 Transfer Registers

These primitives request the transfer of one or more main processor or coprocessor registers. The PC and CA bits are allowed and are processed as described in 8.7.1 Response Register: Detail. The dr bit determines the direction of the transfer. If dr = 0, the register operand is transferred from the main processor or effective address to the coprocessor. If dr = 1, the register operand is transferred from the coprocessor to the main processor or effective address.

## 8.8.12.1 TRANSFER SINGLE MAIN PROCESSOR REGISTER

This primitive indicates the desired main processor data or address register in its four least-significant bits. This primitive is allowed in general, branch, and conditional instruction. If D/A = 0, the register transferred is a data register, and if D/A = 1, the register transferred is an address register. A long word is transferred to or from the coprocessor operand register.

| 15  | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|-----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA  | PC | dr | 0  | 1  | 1  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | D/A | Register |

## 8.8.12.2 TRANSFER MAIN PROCESSOR CONTROL REGISTER

This primitive requests the transfer of a main processor control register. This primitive is allowed in general, branch, and conditional instructions. The main processor first reads a control register selector from the coprocessor register selector register. The register selector is evaluated and the long word main processor control register is transferred to or from the coprocessor operand register. The register selector encoding is the same as for the MOVEC instruction as shown below. If the control register selector is not recognized, the main processor aborts the instruction and takes a protocol violation exception.

| 15  | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|-----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA  | PC | dr | 0  | 1  | 1  | 0 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

| A/D | Register | Control Register |
|-----|----------|------------------|
|     |          |                  |

| Hex | Control Register                     |
|-----|--------------------------------------|
| 000 | Source Function Code (SFC) register. |
| 001 | Destination Function Code (DFC) register. |
| 002 | Cache Control Register (CACR).       |
| 800 | User Stack Pointer (USP).            |
| 801 | Vector Base Register (VBR).          |
| 802 | Cache Address Register (CAAR).       |
| 803 | Master Stack Pointer (MSP).          |
| 804 | Interrupt Stack Pointer (ISP).       |

All other codes cause an illegal instruction exception.

## 8.8.12.3 TRANSFER MULTIPLE MAIN PROCESSOR REGISTERS

This primitive requests the transfer of multiple main processor data or address registers. This primitive is allowed in general, branch, and conditional instructions. The main processor first reads the coprocessor register selector register. The main processor uses the register selector value as a bit mask in the same manner as the M68000 MOVEM instruction, with bit zero.

---

## Page 175

# 8.8.12.4 TRANSFER MULTIPLE COPROCESSOR REGISTERS

This primitive allows multiple coprocessor registers to be transferred to or from the effective address location. This primitive is permitted only with the general instruction. The indicated length is the length of each operand or register. Lengths are restricted to even values, odd valued lengths cause a protocol violation.

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0 | 0 | 0 | 0 | 1 | Length |

The main processor first reads the coprocessor register selector register. Each bit in the selector mask requires one coprocessor register to be transferred to or from the coprocessor operand register as a single operand (as described in 8.6.8 Operand Register ($10)).

The coprocessor uses the bit mask to indicate which register(s) are to be transferred, but the main processor simply counts the bits to determine when the required number of registers have been transferred. This limits the number of registers transferred by a single instruction to 16. The main processor evaluates the effective address to determine the memory locations to or from which the multiple registers are to be transferred. If the transfer is to the coprocessor, only post-increment or control addressing modes are allowed. If the transfer is from the coprocessor, only pre-decrement or alterable control address modes are allowed.

For the post-increment, control or alterable control addressing modes, successive registers are transferred from or to memory locations with increasing addresses. For the pre-decrement addressing mode, successive registers are transferred to memory locations with decreasing addresses, with bytes within a register stored with increasing addresses. Figure 8-23 shows the resulting order of the registers in memory when transferring two six-word coprocessor registers using the pre-decrement address mode. The number of registers and bytes appear in the order transferred.

```
Lower	         31                                  0
Addresses	
|                |------------------------------------|	
|                 Register 1 (Written Second)          |
|                |------------------------------------|	
|                 Byte Length = 1 (Written First)      |
|                |------------------------------------|	
|                 Register 0 (Written First)           |
|                |------------------------------------|	
|                 Byte 0 (Written Last)                |
Higher          |------------------------------------|
Addresses       (An-2xLength)      
(An-Length)                              (An)                         
Address Register Location Before Operation

Figure 8-23. Transfer Multiple Coprocessor Registers Example
```

---

## Page 176

# 8.8.13 Transfer Status Register and Program Counter

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|
| CA | PC | dr | 0  | 0  | 0  | 1  | SP | 0  | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

Either the main processor status register or both the status register and the scanPC are transferred between the main processor and coprocessor. This primitive is permitted only with the general instruction. The PC and CA bits are allowed and are processed as described in **8.7.1 Response Register: Detail**.

The dr bit indicates the direction of transfer. If dr = 0, the transfer is from main processor to coprocessor, and if dr = 1, the transfer is from coprocessor to main processor. The main processor status register is always transferred. When SP = 1 (scanPC transfer), the scanPC is also transferred between the main processor and the coprocessor. If both the status register and the scanPC are transferred, the order depends on the direction of transfer. If dr = 0, first the scanPC is transferred to the coprocessor instruction address register, and then the status register is transferred to the operand register. If dr = 1, first the operand register is transferred to the status register, and then the instruction address register is transferred to the scanPC.

This primitive allows a coprocessor to change the main processor program flow with other than a branch type instruction. Transfers to the status register allow a coprocessor to affect the trace mode, supervisor/user state, and the interrupt mask, as well as the main processor condition codes. Execution of this primitive will cause a trace exception if T1/T0 was equal to 01 (trace on change of flow) when the instruction started execution. Also, any instruction words prefetched beyond the scanPC location when this primitive is issued will be discarded. The processor will then refill the instruction pipe from the scanPC address (either the old, or a new address) in the address space indicated by the new status register S bit.

# 8.9 COPROCESSOR INTERFACE PROTOCOL: DETAIL

The following paragraphs provide a detailed description of the interprocessor protocol.

## 8.9.1 Coprocessor Operands

Coprocessors need access to various pieces of data in the system to perform their functions. This data may be in memory locations, the address of memory locations, or in main processor registers. In addition, the coprocessor may need to store data into main processor registers or memory locations. Memory transfers may take different forms, depending on whether the coprocessor is a DMA or a non-DMA coprocessor.

### 8.9.1.1 COPROCESSOR TYPES

Coprocessors are divided into two types by their bus utilization characteristics. A coprocessor is a DMA coprocessor if it can control the bus independent of the main processor. A coprocessor is a non-DMA coprocessor if it does not have the capability of controlling the bus. Both coprocessor types utilize the same protocol and main processor resources.

---

## Page 177

A coprocessor that has a relatively low data throughput requirement may be implemented as a non-DMA coprocessor. All operand transfers are conducted by the main processor, at the request of the coprocessor, and the coprocessor is not required to be able to place addresses on the bus and provide bus control.

A coprocessor that requires a large data throughput should be implemented as a DMA coprocessor for maximum performance. A DMA coprocessor is capable of controlling the bus when necessary, including fetching and storing operands. A DMA coprocessor must be able to provide a full address and respond to all bus cycle termination conditions.

## 8.9.1.2 OPERANDS TO/FROM MEMORY.

The following paragraphs describe the operands transferred to/from memory for non-DMA and DMA coprocessors.

### 8.9.1.2.1 Non-DMA Coprocessor.

Operands that must be transferred from memory to the coprocessor are first read by the main processor into a temporary register. They are then written to the coprocessor operand register. Operands flowing from the coprocessor to memory are transferred in a similar fashion: first a read by the main processor from the coprocessor operand register into a temporary register, then a write to memory. These transfers are shown in Figures 8-24 and 8-25.

Operands of multiple bytes are transferred in order of ascending memory addresses (except when the pre-decrement addressing mode is used). Alignment of data transfers to or from the operand register is detailed in **8.6.8 Operand Register (§10).** The main processor is responsible for proper alignment of word or long word operand parts that are accessed at memory locations with odd byte or word addresses.

### 8.9.1.2.2 DMA Coprocessor.

Operands may be transferred by the coprocessor itself acting as a bus master. A DMA coprocessor may also use the method that non-DMA coprocessors must use if the designer desires.

## 8.9.2 Operand to/from Processor Registers.

Operands to be transferred from main processor registers to a DMA or non-DMA coprocessor are moved with a series of main processor write cycles. Similarly, operands that are to be transferred to main processor registers are done with a series of main processor read cycles. The flow for these operations is similar to that for memory operands, but the bus cycles to access memory are not needed.

---

## Page 178

# Protocol for Memory Operand to Non-DMA Coprocessor

| Processor                                          | Coprocessor                                                   |
|----------------------------------------------------|---------------------------------------------------------------|
| Read Operand Part from Memory                      | Request Operand Read                                          |
| 1) Address = Operand-Part Address                  | 1) Response Register Function = Transfer Data to Coprocessor |
|                                                    | 2) Response Register Parameter = Operand Length               |
| Write Data to Coprocessor                          | Receive Data                                                  |
| 1) Address = Coprocessor Operand Register          | 1) Accept Operand-Part                                        |
| 2) Data = Operand-Part                             |                                                               |
| Continue Until Finished                            |                                                               |
| 1) If Operand Finished, Exit                       |                                                               |
| 2) Else, Go Back to Read from Memory               |                                                               |

*Figure 8-24. Protocol for Memory Operand to Non-DMA Coprocessor*

# Protocol for Non-DMA Coprocessor Operand to Memory

| Processor                                          | Coprocessor                                                   |
|----------------------------------------------------|---------------------------------------------------------------|
| Read Operand Part From Coprocessor                 | Request Operand Write                                         |
| 1) Address = Coprocessor Operand Register          | 1) Response Register Function = Transfer Data to Coprocessor |
|                                                    | 2) Response Register Parameter = Operand Length               |
| Write Data to Memory                               | Supply Data                                                   |
| 1) Address = Operand-Part Address                  | 1) Data = Operand-Part                                        |
| 2) Data = Operand-Part                             |                                                               |
| Continue Until Finished                            |                                                               |
| 1) If Operand Finished, Exit                       |                                                               |
| 2) Else, Go Back to Read from Coprocessor          |                                                               |

*Figure 8-25. Protocol for Non-DMA Coprocessor Operand to Memory*

## 8.10 General Type Instruction Protocol

Figure 8-26 shows the protocol between the main processor and the coprocessor for a coprocessor general instruction. This is a functional description. For bus cycle timing, refer to **SECTION 10 ELECTRICAL SPECIFICATIONS**. The main processor writes the coprocessor command word to the coprocessor command register. The coprocessor updates the response register to indicate any services required of the main processor. The main processor reads the coprocessor response register and takes the appropriate action.

All primitives are legal with branch of conditional instructions except those that require the evaluation of an effective address, use of previous effective address, take address from coprocessor and transfer data, or transfer of main processor status register or scanPC. See Figure 8-27.

---

## Page 179

# Protocol for Processing General Instruction

## Processor

**Transfer Instruction**

1. Write Coprocessor Command Word to Coprocessor Command Register

**Read Response**

1. Read Coprocessor Response Register
2. If Busy, Go Back to Reinitiate Instruction
3. If Exception, Acknowledge and Process
4. Else, Perform Requested Services
5. If Come Again, Go Back to Read Response
6. Resume Processing

## Coprocessor

**Receive Instruction**

1. Evaluate Command
2. Update Response Register

*Figure 8-26. Protocol for Processing General Instruction*

---

# Protocol for Processing Branch or Conditional

## Processor

**Transfer Condition**

1. Write Condition to Evaluate to Coprocessor Condition Register

**Read Response**

1. Read Coprocessor Response
2. If Busy, Go Back to Reinitiate Instruction
3. If Exception, Acknowledge and Process
4. Else, Perform Requested Services
5. If Primitive is Not Null-Done Go Back to Read Response
6. If Condition is True, Terminate Instruction True
7. If Condition is False, Terminate Instruction False

## Coprocessor

**Receive Condition**

1. If Busy, Return Busy or Null/CA
2. If Not Busy, Evaluate Specified Condition
3. Reflect Results in Coprocessor Response Register

*Figure 8-27. Protocol for Processing Branch or Conditional*

---

# 8.11 General and Conditional Instruction Termination

The communication between the main processor and coprocessor continues until both processors determine that synchronization is no longer necessary. The simplest case is a coprocessor requested exception. After the main processor acknowledges the exception, no further communication occurs between the processors until the next coprocessor instruction begins execution, or the main processor resumes execution of the suspended instruction via RTE.

The branch and conditional type instructions can terminate only on a null-done primitive. The general type instruction can terminate on any primitive with come-again not set. In the general case, after the main processor has processed a non-null primitive with come-again not set (CA = 0), it processes the termination as if it had received a null-done without processing finished set (PF = 0). Table 8-4 lists the conditions and the main processor actions during instruction termination. The processor performs the actions associated with the first table entry for which the conditions are satisfied.

---

8-28

---

## Page 180

# Table 8-4. Termination Processing Conditions and Actions

| Conditions     | CA | PF | TPEND | IA | IPEND | Main Processor Action                              |
|----------------|----|----|-------|----|-------|----------------------------------------------------|
|                | 0  | X  | 0     | X  | X     | Begin Execution of Next Instruction                |
|                | 0  | 0  | 1     | X  | X     | Read Response Register Again                       |
|                | 0  | 1  | 1     | X  | X     | Take Trace Exception                               |
|                | X  | X  | 1     | 1  | 1     | Take Interrupt Exception                           |
|                | 1  | X  | X     | X  | X     | Read Response Register Again                       |

*Note*:
- TPEND — the main processor signal indicating that a trace exception is to be taken at the completion of this instruction.
- IPEND — the main processor signal indicating that a valid interrupt request is pending.
- X — don’t care

# 8.12 Coprocessor Internal State Frame

The coprocessor save and restore instructions transfer the internal state of the coprocessor to and from memory. Figure 8-28 shows the memory organization of this information. The first word of the frame, referred to as the format word, contains a format identifier which is coprocessor-defined and verified, and a length operand used by both processors. The length operand is the number of bytes of the internal state information, and does not include the format word itself nor the next word. The next word in memory is not used, and allows the frame to be long word aligned. The internal state information must be an integral multiple of four bytes in length with the information transferred to and from the coprocessor four bytes at a time. The internal state coming from the coprocessor is stored in the frame starting at the lower addresses, and is restored to the coprocessor from memory starting from the higher addresses of the frame.

```
| Save Order | Restore Order | 31 | Format | 23 | Length | 15 | (Unused, Reserved) | 7 | 0 |
|------------|---------------|----|--------|----|--------|----|--------------------|---|---|
| 0          | 0             |    |        |    |        |    |                    |   |   |
| n          | 1             |    |        |    |        |    |                    |   |   |
| n-1        | 2             |    | Coprocessor-Dependent Information               |   |   |
| n-2        | 3             |    |                                              |   |   |
| •          |               |    |                                              |   |   |
| •          |               |    |                                              |   |   |
| •          |               |    |                                              |   |   |
| 1          | n             |    |                                              |   |   |
```

*Figure 8-28. Coprocessor Internal State Frame*

The contents of the format length word read from the coprocessor some or restore register has some additional meaning. The format code and length value are contained in bits 8-15 and 0-7, respectively, of the word read from the save register and written to the restore register. The format codes are shown in Table 8-5.

# Table 8-5. Coprocessor Internal State Format Codes

| Format (Hex) | Length | Meaning              |
|--------------|--------|----------------------|
| 00           | XX     | Empty, Reset         |
| 01           | XX     | Not Ready, Come Again|
| 02-0F        | XX     | Reserved, Format Error|
| 10-FF        | Length | Coprocessor Defined  |

---

## Page 181

# 8.13 Save Instruction Protocol

In a multiprogramming environment, not all processes will make use of all coprocessors. In order to distinguish when a process is making use of instructions for a particular coprocessor, a special format code is used. This format code ($00) indicates that the coprocessor has no user-loaded information. If the operating system detects this format word, it need not save or restore the user-visible state information. This format is also appropriate for initializing the coprocessor state of a process before it is first dispatched.

The save operation may involve suspending execution of an instruction, with the capability of resuming execution when the state is restored. For efficiency reasons, and if no further services are required of the main processor to complete the execution of the instruction, the coprocessor designer may elect to complete the execution of the instruction in order to reduce the size of the saved state. Should this be desired, the $01 format indicates that the save function is temporarily delayed and the main processor may process interrupts, if necessary, and then read the format register again. This same format allows the coprocessor to free the system bus when the coprocessor needs time to prepare for either a save or restore operation.

During a restore operation, the coprocessor is required to validate the format word. If the format code is not recognized by the coprocessor, or the length field is inappropriate for the given code, the coprocessor may notify the main processor of this fact. It does this by returning any of $02-$0F format codes when the restore register is read, and the main processor will take a format exception.

The internal state frame must include all user invisible registers, pending exceptions, status bits, etc. that are required by the coprocessor to resume the execution of a suspended instruction at the point of suspension. If there is user visible information which may be saved and restored by general type data movement instructions, the inclusion of this information in the internal state frame is optional.

The protocol between the main processor and coprocessor while processing a coprocessor save type instruction is shown in Figure 8-29. This is a functional description; for bus cycle timing, refer to **SECTION 10 ELECTRICAL SPECIFICATIONS**. The main processor initiates the save operation within the coprocessor by reading the coprocessor interface save register. The coprocessor responds by suspending operation and transmitting the internal machine state to the main processor.

The data read from the save register is the format word for the internal state frame (see **8.12 COPROCESSOR INTERNAL STATE FRAME**). If the coprocessor must delay before suspending operation, it indicates this by returning the come-again format ($01), which allows the main processor to check for pending interrupts before again reading the save register. Otherwise, using the format/length word, the main processor evaluates the effective address of the internal state frame, and writes the format/length word in the frame. The main processor reads the coprocessor state data from the operand register one long word at a time and stores it in memory starting at the highest address of the frame. After the save operation, the coprocessor should be in the idle state with no pending exceptions.

---

## Page 182

# Protocol for Processing Save Operation

![Figure 8-29. Protocol for Processing Save Operation]

## Processor

- Initiate Save
  1. Read Coprocessor Save Register

- Validate Format
  1. If Come-Again, Repeat Read of Save Register
  2. Evaluate Effective Address
  3. Store Format Word at Effective Address

- Save Internal State
  1. Read Four Bytes of Internal State from Coprocessor Operand Register
  2. Write Four Bytes of Internal State to Memory
  3. Repeat until Entire State is Saved

## Coprocessor

- Return Format
  1. Determine Readiness
  2. Data = Come-Again or Format Type and Length

## Restore Instruction Protocol

Figure 8-30 shows the protocol between the main processor and a coprocessor that is processing a coprocessor restore instruction. This is a functional description; for bus cycle timing, refer to **SECTION 10 ELECTRICAL SPECIFICATIONS**. The main processor initiates the restore operation by reading the state format word from the internal state frame at the effective address location and then writing the format word to the restore register. The length field in the format word defines the size of the state. The coprocessor validates the format word, and the main processor reads the restore register. If the format is invalid, the coprocessor returns the invalid format code ($02:$0F); the main processor acknowledges the exception to the control register and takes a format error exception. If the coprocessor must delay before beginning the restore of the data, it returns the come-again format code ($01). It should be noted that the main processor will not service pending interrupts while waiting to start a restore operation, as it will for a save operation. If the format is valid, the coprocessor returns the format word. The main processor reads the coprocessor’s state from memory starting at the beginning of the frame and writes it to the operand register one long word at a time.

## Exception Processing

It is the responsibility of the main processor to coordinate exception handling for all coprocessors. Exception handling for a main processor with a coprocessor follows the same conventions defined for a main processor alone. Coprocessor exceptions are generally group two exceptions (refer to Table 6-3 Exception Groups), but the coprocessor interface includes provisions for group four exceptions, namely, trace and interrupts.

Exception processing includes storing some of the main processor state into memory, fetching the address of the exception handler routine from a memory location derived from the exception vector number, and then beginning execution of the exception handler routine. For coprocessor detected exceptions, the coprocessor provides the exception vector number.

---

## Page 183

When the exception handler has completed execution, the handler will then exit and execution of the main program will resume:

a) at the beginning of the instruction at which the exception was reported (pre-instruction exception),  
b) at the point where the exception occurred (mid-instruction exception), or  
c) at the beginning of the next instruction (post-instruction exception).

| PROCESSOR | COPROCESSOR |
|-----------|-------------|
| Initiate Restore Operation | Receive Restore Command |
| 1) Evaluate Effective Address | 1) Evaluate Format |
| 2) Read Format Word at Effective Address | 2) Data = Invalid Format, Not Ready, or Same Format Word |
| 3) Write Format Word to Coprocessor Restore Register |  |
| Validate Format |  |
| 1) Read Coprocessor Restore Register |  |
| 2) If Invalid Format, Take Format Error Exception |  |
| 3) If Come-Again, Repeat Read of Restore Register |  |
| Restore Internal State |  |
| 1) Read Four Bytes of Internal State from Memory |  |
| 2) Write Four Bytes of Internal State to Coprocessor Operand Register |  |
| 3) Repeat until Entire State is Restored |  |

**Figure 8-30. Protocol for Processing Restore Operation**

### 8.15.1 Coprocessor Detected Exceptions

A coprocessor-detected exception is indicated in the response register. The main processor acknowledges the coprocessor exception by writing to the coprocessor control register to clear the exception. The main processor then takes the exception.

Coprocessor detected exceptions describe all exceptions that are perceptible to the coprocessor whether they are also perceptible to the main processor or not. An illegal command or an invalid data operand command are just two examples.

When the coprocessor is ready to report an exception, the coprocessor reflects this information in the coprocessor response register, so that the main processor will take the exception when it next reads the response register. The information in the response register includes the code for the take-exception primitive and the vector number to be taken. Figure 8-31 shows the protocol for a coprocessor-detected exception.

### 8.15.2 Coprocessor Internal Exceptions

Many coprocessor exceptions originate from within the coprocessor. As such, exception handling for this type of exception can be simplified since there are no exceptions involving the bus. Exceptions that can occur include illegal instructions, computation error conditions, traps, and various other internally raised conditions.

---

## Page 184

# Figure 8-31. Protocol for Coprocessor Detected Exceptions

| PROCESSOR                           | COPROCESSOR                                     |
|-------------------------------------|-------------------------------------------------|
| **Read Coprocessor Response**       | **Respond to Processor**                        |
| 1) Address = Coprocessor Response Register | 1) Response Register Function = Take Exception |
| 2) R/W = Read                      | 2) Response Register Parameter = Vector Number  |

| **Main Processor Exception Handling** |
|---------------------------------------|
| 1) Evaluate Exception                 |
| 2) Write Exception Acknowledge to Coprocessor Control Register |
| 3) Evaluate Vector                    |
| 4) Begin Execution of Exception Handler |

## 8.15.2.1 Protocol Violation

A protocol violation occurs if the main processor and coprocessor communication has a failure. A coprocessor protocol violation is a coprocessor-detected failure. If the coprocessor interface is expecting an access to the operand register, operand address register, instruction address register, or register selector register, and instead, the command register or condition register is accessed, the coprocessor should terminate the access by returning DSACKx and signaling a protocol violation in the response register the next time it is read. Similarly, if the operand register, operand address register, instruction address, or register selector register are accessed when not expected, a protocol violation is signaled. When the main processor next reads the response register, the coprocessor reports the appropriate exception type and vector number. This should be (but is not required to be) the mid-instruction exception form in order to use the same exception stack frame as the main processor detected protocol violation. Acknowledging the protocol violation exception clears the failure signal.

A read of the save register is always valid, as is a write to the restore register. Protocol violations never occur during save and restore instructions; however, format errors and F-line exceptions may occur. All innocuous bus accesses, not covered above, do not cause exceptions.

## 8.15.2.2 Illegal Commands and Conditions

Detection of an illegal coprocessor command word or condition selection must be performed by the coprocessor. This exception is reflected in the coprocessor response register as a pre-instruction exception primitive. Following the write of the illegal coprocessor command or condition, the main processor immediately reads the response register. The response register indicates to the main processor that an illegal instruction has occurred and provides the F-line emulator vector number. The coprocessor designer should ensure that no coprocessor context is unrecoverably altered if this exception is reported.

## 8.15.2.3 Data Processing Related Exceptions

If there is an exception pending from a previous concurrent coprocessor instruction, such as a trap or computation error, the coprocessor reports that exception when the main processor next initiates a general, branch, or conditional instruction. When the main processor reads the response register, the response indicates to the main processor that a trap or computation error has occurred by requesting a pre-instruction exception and providing the vector to the proper exception handling routine. The main processor acknowledges and clears the exception by providing the vector to the proper exception handling routine.

---

## Page 185

# 8.15.3 Coprocessor External Exceptions

The exceptions detected by a DMA coprocessor that are generated externally include those associated with bus activity, and any system related exceptions. When a bus cycle associated exception occurs, it is only applicable to the processor controlling the bus. System exceptions are non-bus cycle associated events (like interrupts) detected by either coprocessors or the main processor, even when that processor is not the bus master. The actions to be taken by the coprocessor and the main processor are not general since it is highly dependent upon the exception encountered.

When an address error or bus error occurs, which is detected by a DMA coprocessor, any information necessary to handle the exception should be stored into system accessible registers, and the exception is reflected in the coprocessor response register. The coprocessor then relinquishes control of the bus and awaits the next access by the main processor during which the response is read. The response indicates to the main processor that a bus cycle fault has occurred and provides a take mid-instruction exception with a vector to the proper exception handler routine.

# 8.16. MAIN PROCESSOR DETECTED EXCEPTIONS

The following paragraphs describe the main processor detected exceptions.

## 8.16.1 Protocol Violation

A response register function value of all zeros or all ones is not allowed as a legal primitive. These, or any other such invalid primitives detected by the main processor are not signaled to the coprocessor. Instead, in order to provide for emulation of future extensions of the coprocessor interface, the main processor takes an exception, using the protocol violation vector and the mid-instruction exception stack frame. This allows the operating system to emulate any extensions to the interface, and then return.

## 8.16.2 Illegal Instruction

The main processor may deem properly formed requests invalid if they specify operations that are illegal, such as writing to a non-alterable effective address. Such invalid primitives detected by the main processor are signaled to the coprocessor by writing the abort code to the coprocessor control register. Then the main processor takes an exception using the F-line emulator vector and the pre-instruction exception stack frame. This allows the operating system to emulate any extensions to the coprocessor, and then return. This assumes that no destructive primitives have been processed in this instruction prior to the receipt of the primitive that caused the exception (refer to 8.8.2 Busy).

## 8.16.3 Trace

When the main processor is executing in the trace mode, it is desirable that any coprocessor instructions, either concurrent or non-current, have finished processing.

---

## Page 186

# 8.16.4 Interrupts

When the coprocessor is busy processing an instruction, but requires further help from the main processor in order to finish the instruction, it should allow the main processor to service interrupts by responding with the null primitive, with come-again and interrupts allowed. If there are no interrupts pending, the main processor simply returns to query the response register again. If there is a pending interrupt, the main processor takes the interrupt exception, using the mid-instruction stack frame. After the interrupt handler has processed the interrupt, it can return and the main processor again queries the response register. Thus, to the coprocessor, the receipt of an interrupt by the main processor appears like an extraordinarily slow main processor. If the processor must be redispatched after the interrupt is processed, the state of the coprocessor may be saved by the save instruction and restored later.

# 8.16.5 Address Error, Bus Error

While processing coprocessor instructions, bus cycle faults may occur during the CPU space cycles used to communicate with the coprocessor, or during memory cycles while the main processor is accessing data or instructions. If the main processor receives a fault while running the bus cycle which initiates a coprocessor instruction, it assumes that there is no coprocessor in the system, and takes an F-line emulator exception. If any other coprocessor access is faulted, it assumes that the coprocessor has failed, takes a bus error exception, and indicates a data cycle fault in the bus error stack frame.

If the main processor has a memory fault, while executing a coprocessor instruction, it takes an address error or bus error exception. After the fault handler has corrected the fault condition, it may return, and the communication with the coprocessor continues as if the fault had not occurred. If the processor must be redispatched while the fault condition is being corrected, the state of the coprocessor may be saved by the save instruction and restored later by a restore instruction.

# 8.17 RESET

When reset occurs at the coprocessor, regardless of the operation currently being executed, the coprocessor should be reset, and if appropriate, initialized. At the discretion of the system designer, there may be a distinction made between an entire system reset and processor reset.

---

## Page 187

# Coprocessor Instruction and Primitive Formats

A summary of the coprocessor instruction formats and coprocessor primitive formats are given in the following paragraphs.

## Coprocessor Instructions

Figure 8-32 shows the coprocessor instruction formats.

### cpGEN

| **15** | **14** | **13** | **12** | **11** | **10** | **9** | **8** | **7** | **6** | **5** | **4** | **3** | **2** | **1** | **0** |
|--------|--------|--------|--------|--------|--------|-------|-------|-------|-------|-------|-------|-------|-------|-------|-------|
| 1      | 1      | 1      | 1      | Cp-Id  | 0     | 0     | 0     | **Effective Address**                                                   |
| **Coprocessor Command**                                                                                           |
| **Optional Effective Address or Coprocessor Defined Extension Words**                                             |

### cpBcc.W

| **15** | **14** | **13** | **12** | **11** | **10** | **9** | **8** | **7** | **6** | **5** | **4** | **3** | **2** | **1** | **0** |
|--------|--------|--------|--------|--------|--------|-------|-------|-------|-------|-------|-------|-------|-------|-------|-------|
| 1      | 1      | 1      | 1      | Cp-Id  | 0     | 1     | 0     | **Condition Selector**                                                   |
| **Optional Coprocessor Defined Extension Words**                                                                |
| **Displacement**                                                                                                |

### cpBcc.L

| **15** | **14** | **13** | **12** | **11** | **10** | **9** | **8** | **7** | **6** | **5** | **4** | **3** | **2** | **1** | **0** |
|--------|--------|--------|--------|--------|--------|-------|-------|-------|-------|-------|-------|-------|-------|-------|-------|
| 1      | 1      | 1      | 1      | Cp-Id  | 0     | 1     | 1     | **Condition Selector**                                                   |
| **Optional Coprocessor Defined Extension Words**                                                                |
| **Displacement — High**                                                                                        |
| **Displacement — Low**                                                                                         |

### cpScc

| **15** | **14** | **13** | **12** | **11** | **10** | **9** | **8** | **7** | **6** | **5** | **4** | **3** | **2** | **1** | **0** |
|--------|--------|--------|--------|--------|--------|-------|-------|-------|-------|-------|-------|-------|-------|-------|-------|
| 1      | 1      | 1      | 1      | Cp-Id  | 0     | 0     | 1     | **Effective Address**                                                   |
| **(Reserved)**                                                                                                 |
| **Condition Selector**                                                                                        |
| **Optional Coprocessor Defined Extension Words**                                                              |

### cpDBcc

| **15** | **14** | **13** | **12** | **11** | **10** | **9** | **8** | **7** | **6** | **5** | **4** | **3** | **2** | **1** | **0** |
|--------|--------|--------|--------|--------|--------|-------|-------|-------|-------|-------|-------|-------|-------|-------|-------|
| 1      | 1      | 1      | 1      | Cp-Id  | 0     | 0     | 1     | 0     | **1** | **Register**                                    |
| **(Reserved)**                                                                                                 |
| **Condition Selector**                                                                                        |
| **Optional Coprocessor Defined Extension Words**                                                              |
| **Displacement**                                                                                              |

_Figure 8-32. Coprocessor Instruction Formats (Sheet 1 of 2)_

---

## Page 188

# cpTRAPcc

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0 | 0 | 1 | 1 | 1 | 1 | 1 | Opmode |

(Reserved) | Condition Selector  
Optional Coprocessor Defined Extension Words  
Optional Word or Long Word Operand  

## SAVE

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 1 | 0 | 0 | Effective Address |

Effective Address Extension Words (If Any, 1-5 Words)  

## RESTORE

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 1 | 0 | 1 | Effective Address |

Effective Address Extension Words (If Any, 1-5 Words)  

**Figure 8-32. Coprocessor Instruction Formats (Sheet 2 of 2)**

## 8.18.2 Coprocessor Primitives

The coprocessor primitive formats are given, in numerical order, in Figure 8-33. In addition to the primitives shown, a primitive response with a function field (bits 8-13) of $00 or $3F will always cause a protocol violation. The primitive function values of $0B, $18-$1B, $28-$2B, and $39-$3E also cause a protocol violation, but are undefined and reserved for future use by Motorola.

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | PC | 1  | 0  | 0  | 1  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

Busy  

| CA | PC | dr | 0  | 0  | 0  | 1  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | Length |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|--------|
|    |    |    |    |    |    |    |    |    |    |    |    |    |    |    |        |

Transfer Multiple Coprocessor Registers  

| CA | PC | dr | 0  | 0  | 0  | 0  | 0  | 1  | SP | 0  | 0  | 0  | 0  | 0  | 0  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|

Transfer Status Register and ScanPC  

| CA | PC | 0  | 0  | 0  | 1  | 1  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|

Supervisor Check  

| CA | PC | dr | 0  | 0  | 1  | 0  | 1  | 0  | Length |
|----|----|----|----|----|----|----|----|----|--------|

Take Address and Transfer Data  

| CA | PC | dr | 0  | 0  | 1  | 1  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|

Transfer Multiple Main Processor Registers  

**Figure 8-33. Coprocessor Primitive Formats (Sheet 1 of 2)**

---

## Page 189

# Transfer Operation Word

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 0  | 1  | 1 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

# Null

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 1  | 0  | 0 | IA | 0 | 1 | 0 | 0 | 0 | 0 | PF | TF |

# Evaluate Effective Address and Transfer Address

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 1  | 0  | 1 | 0 | 1 | 0 | Length |

# Transfer Single Main Processor Register

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0    |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|------|
| CA | PC | dr | 0  | 1  | 1  | 0 | 0 | 0 | 0 | 0 | D/A | Register |

# Transfer Main Processor Control Register

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0    |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|------|
| CA | PC | dr | 0  | 1  | 1  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0  |

# Transfer To/From Top of Stack

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0  | 1  | 1  | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 0 |

# Transfer Instruction Stream

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 1  | 1  | 1  | 1 | 1 | 1 | 1 | Length |

# Evaluate Effective Address and Transfer Data

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0         |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|-----------|
| CA | PC | dr | 1  | 0  | 0  | Valid EA | Length |

# Take Pre-Instruction Exception

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0         |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|-----------|
| 0  | PC | 0  | 1  | 1  | 1  | 0 | 0 | Vector Number |

# Take Mid-Instruction Exception

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0         |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|-----------|
| 0  | PC | 0  | 1  | 1  | 1  | 0 | 1 | Vector Number |

# Take Post-Instruction Exception

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0         |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|-----------|
| 0  | PC | 0  | 1  | 1  | 1  | 1 | 1 | Vector Number |

# Write to Previously Evaluated Effective Address

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0    |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|------|
| CA | PC | 1  | 0  | 0  | 0  | 0 | 0 | Length |

**Figure 8-33. Coprocessor Primitive Formats (Sheet 2 of 2)**

8-38

---

## Page 190

# SECTION 9
## INSTRUCTION EXECUTION TIMING

This section describes the instruction execution times of the MC68020 in terms of external clock cycles.

### 9.1 TIMING ESTIMATION FACTORS

The advanced architecture of the MC68020 makes exact instruction timing calculations difficult due to the effects of:

1. An On-Chip Instruction Cache and Instruction Prefetch,
2. Operand Misalignment, and
3. Instruction Execution Overlap.

These factors make MC68020 instruction set timing difficult to calculate on a single instruction basis since instructions vary in execution time from one context to another. A detailed explanation of each of these factors follows.

#### 9.1.1 Instruction Cache and Prefetch

The on-chip cache of the MC68020 is an instruction-only cache. Its purpose is to increase execution efficiency by providing a quick-store for instructions.

Instruction prefetches that hit in the cache will occur with no delay in instruction execution. Instruction prefetches that miss in the cache will cause an external memory cycle to be performed, which may overlap with internal instruction execution. Thus, while the execution unit of the microprocessor is busy, the bus controller prefetches the next instruction from external memory. Both cases are illustrated in later examples.

When prefetching instructions from external memory, the microprocessor will utilize long word read cycles. When the read is aligned on a long word address boundary, the processor reads two words, which may load two instructions at once, or two words of a multi-word instruction. The subsequent instruction prefetch will find the second word is already available and there is no need to run an external bus cycle (read).

The MC68020 always prefetches long words. When an instruction prefetch falls on an odd word boundary (e.g., due to a branch to an odd word location), the MC68020 will read the even word associated with the long word base address at the same time as (32-bit memory) or before (8- or 16-bit memory) the odd word is read. When an instruction prefetch falls on an even word boundary (as would be the normal case), the MC68020 reads both words at the long word address, thus effectively prefetching the next two words.

---

## Page 191

# 9.1.2 Operand Misalignment

Another significant factor affecting instruction timing is operand misalignment. Operand misalignment has impact on performance when the microprocessor is reading or writing external memory. In this case the address of a word operand falls across a long word boundary or a long word operand falls on a byte or word address which is not a long word boundary. While the MC68020 will automatically handle all occurrences of operand misalignment, it must use multiple bus cycles to complete such transfers.

# 9.1.3 Concurrency

The MC68020 allows concurrency to take place when executing instructions. The main elements participating in this concurrency are the bus controller and the sequencer. The bus controller is responsible for all bus activity. The sequencer controls the bus controller, instruction execution, and internal processor operation, such as calculation of effective addresses and setting of condition codes. The sequencer is responsible for initiating instruction prefetches, decoding and validating incoming instructions in the pipe.

The bus controller and sequencer can operate on an instruction concurrently. The bus controller can perform a read or write while the sequencer controls an effective address calculation or sets the condition codes. The sequencer may also request a bus cycle that the bus controller cannot immediately perform. In this case the bus cycle is queued and the bus controller runs the cycle when the current cycle is complete.

Concurrency of operation between the sequencer and bus controller introduces ambiguity into the calculation of instruction timing due to potential overlap of instruction execution.

# 9.1.4 Overlap

Overlap is the time, measured in clocks, when two instructions execute simultaneously. Overlap is measured as the time that an instruction is executing concurrent to the previous instruction. In Figure 9-1, instructions A and B execute simultaneously and the overlapped portion of instruction B is absorbed in the instruction execution time of A (the previous instruction). The overlap time is deducted from the execution time of instruction B. Similarly, there is an overlap period between instruction B and instruction C, which reduces the attributed execution time for C.

```
|                |                |                |
|----------------|----------------|----------------|
| Instruction A  | Instruction B  | Instruction C  |
| Overlap        | Overlap        |                |
```

*Figure 9-1. Simultaneous Instruction Execution*

---

## Page 192

# Instruction Execution for Instruction Timing Purposes

The execution time attributed to instructions A, B, and C (after considering the overlap) is depicted in Figure 9-2.

![Figure 9-2: Instruction Execution for Instruction Timing Purposes](image-link)

It is possible that the execution time of an instruction will be absorbed by the overlap with a previous instruction for a net execution time of zero clocks.

## 9.1.5 Instruction Stream Timing Examples

A programming example allows a more detailed examination of these effects. The effect of instruction execution overlap on instruction timing is illustrated by the following example instruction stream:

### Instruction

1. MOVE.L D4,(A1)+
2. ADD.L D4,D5
3. MOVE.L (A1),-(A2)
4. ADD.L D5,D6

For the first example, the assumptions are:

1. The data bus is 32 bits,
2. The first instruction is prefetched from an ODD word address,
3. Memory access with no wait states, and
4. The instruction cache is disabled.

For this example, the instruction stream is positioned in 32-bit memory as:

| Address |   |   | Instruction |
|---------|---|---|-------------|
| n       |   |   | MOVE #1     |
| n + 4   |   |   | ADD #2      |
|         |   |   | MOVE #3     |
| n + 8   |   |   | ADD #4      |
|         |   |   | ...         |

---

## Page 193

# Processor Activity

Figure 9-3 shows processor activity on the first example instruction stream. It shows the activity of the external bus, bus controller, the sequencer, and the attributed instruction execution time.

| Clock          | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 | 16 | 17 |
|----------------|---|---|---|---|---|---|---|---|---|----|----|----|----|----|----|----|----|----|
| Bus Activity   |   |   |   |   |   |   |   |   |   |    |    |    |    |    |    |    |    |
|                | Prefetch | Write | Read | Prefetch | Write |    |    |
| Bus Controller | Prefetch Bytes n-8 | Write to (A1) | Read from (A1) | Prefetch Bytes n-12 | Write to -(A2) | Idle |
| Sequencer      | Perform MOVE #1 | Perform ADD #2 | Calculate Source EA for MOVE #3 | Calculate Destination EA for MOVE #3 | Perform MOVE #3 | Perform ADD #3 |
| Instruction Execution Time | MOVE.L D4,(A1)+ |  |  |  | MOVE.L (A1),-(A2)| ADD.L  D5,D6 |
| Clock Count    |     |   |   | (6)  |    |    |    |    | (9) |    |    |    | (1) |

### Legend
- #1 MOVE.L D4,(A1) +
- #2 ADD.L D4,D5
- #3 MOVE.L (A1),-(A2)
- #4 ADD.L D5,D6

**Figure 9-3. Processor Activity Example**

For the first three clocks of this example, the bus controller and sequencer are both performing tasks associated with the MOVE #1 instruction. The next three clocks (clocks four, five, and six) demonstrate instruction overlap. The bus controller is performing a write to memory as part of the MOVE #1 instruction. The sequencer, on the other hand, is performing the ADD #2 instruction for two clocks (clocks four and five) and beginning source effective address (EA) calculations for the MOVE #3 instruction. The bus controller activity completely overlaps the execution of the ADD #2 instruction, causing the ADD #2 attributed execution time to be zero clocks. This overlap also shortens the effective execution time of the MOVE #3 instruction by the one clock because the bus controller completes the MOVE #1 write operation while the sequencer begins the MOVE #3 effective address calculation.

The sequencer continues the source EA calculation for two more clock periods (clocks seven and eight) while the bus controller begins a read for MOVE #3. When counting...

---

## Page 194

# Instruction Execution Timing

The instruction execution time in bus clocks, the MOVE #1 completes at the end of clock 6 and the execution of MOVE #3 begins on clock 7.

Both the sequencer and bus controller continue with MOVE #3 until the end of clock 14, when the sequencer begins to perform ADD #4. Timing for MOVE #3 continues, because the bus controller is still performing the write to the destination of MOVE #3. The bus activity for MOVE #3 completes at the end of clock 15. The effective execution time for MOVE #3 is 9 clocks.

The one clock cycle (clock 15) when the sequencer is performing ADD #4 and the bus controller is writing to the destination of MOVE #3 is absorbed by the execution time of MOVE #3. This shortens the effective execution time of ADD #4 by one clock, giving it an attributed execution time of one clock.

Using the same instruction stream, the second example demonstrates the different affects of instruction execution overlap on instruction timing when the same instructions are positioned slightly differently, in 32-bit memory:

| Address |         |         |
|---------|---------|---------|
| n       | MOVE #1 | ADD #2  |
| n + 4   | MOVE #3 | ADD #4  |
| n + 8   | ...     | ...     |

The assumptions for the second example are:

1. The data bus is 32 bits,
2. The first instruction is prefetched from an EVEN word address,
3. Memory access occur with no wait states, and
4. The cache is disabled.

While the total execution time of the instruction segment does not change in this example, the individual instruction times are significantly different. This demonstrates that the effects of overlap are not only instruction sequence dependent but are also dependent upon the alignment of the instruction stream in memory.

Both Figures 9-3 and 9-4 show instruction execution without benefit of the MC68020 instruction cache. Figure 9-5 shows a third example for the same instruction stream executing in the cache. The assumptions for Example 3 are:

1. The data bus is 32 bits,
2. The cache is enabled and instructions are in the cache, and
3. Memory access occur with no wait states.

---

## Page 195

# Processor Activity for Example 2

| Clock         | 1     | 2     | 3     | 4     | 5     | 6     | 7     | 8     | 9    | 10   | 11   | 12   | 13   | 14   | 15   | 16   | 17   |
|---------------|-------|-------|-------|-------|-------|-------|-------|-------|------|------|------|------|------|------|------|------|------|
| Bus Activity  |       | Write |       | Prefetch |       | Read  |       |       | Write |       | Prefetch |      |      |      |      |      |      |
| Bus Controller|       | Write to (A1)|         | Prefetch Bytes n+8 |          | Read from (A1) |          |      | Write to -(A2) |        | Prefetch Bytes n+12|     |     |     |     |     |     |
| Sequencer     |       | Perform MOVE #1 | Perform ADD #2 | Calculate Source EA MOVE #3 | | Calculate Destination EA MOVE #3 | | Perform MOVE #3 | | Perform ADD #4 | Next Instruction |
| Instruction Execution Time | MOVE.L D4,(A1)+ | | ADD.L D4,D5 | | | MOVE.L (A1),-(A2) | | ADD.L D5,D6 | | | | | |
| Clock Counter | (4)   |       | (3)   |       |         | (6)  |       |       | (3)  |      |      |      |      |      |      |      |      |

# Legend

| Legend                | Code                     |
|-----------------------|--------------------------|
| #1) MOVE.L D4,(A1)+   | ![Legend #1](box)        |
| #2) ADD.L D4,D5       | ![Legend #2](box)        |
| #3) MOVE.L (A1),-(A2) | ![Legend #3](box)        |
| #4) ADD.L D5,D6       | ![Legend #4](box)        |

**Figure 9-4. Processor Activity for Example 2**

# Processor Activity for Example 3

| Clock         | 1     | 2     | 3     | 4     | 5     | 6     | 7     | 8     | 9   | 10   | 11   | 12   |
|---------------|-------|-------|-------|-------|-------|-------|-------|-------|-----|------|------|------|
| Bus Activity  |       | Write |       |       |       | Read  |       |       | Write |     |      |     |
| Bus Controller| Idle  | Write to (A1)| Idle  |       |       | Read from (A1) | Idle  |       | Write to -(A2) |      | Idle |     |
| Sequencer     | Perform MOVE #1 | Perform ADD #2 | Calculate Source EA MOVE #3 | | Calculate Destination EA MOVE #3 | | Perform MOVE #3 | | Perform ADD #4 | | Idle | |
| Instruction Execution Time | MOVE.L D4,(A1)+ | | | | MOVE.L (A1),-(A2) | | ADD.L D5,D6 | | | | | |
| Clock Counter |       | (4)   |       |       |       | (7)   |       |       | (1)  |     |      |     |

# Legend

| Legend                | Code                     |
|-----------------------|--------------------------|
| #1) MOVE.L D4,(A1)+   | ![Legend #1](box)        |
| #2) ADD.L D4,D5       | ![Legend #2](box)        |
| #3) MOVE.L (A1),-(A2) | ![Legend #3](box)        |
| #4) ADD.L D5,D6       | ![Legend #4](box)        |

**Figure 9-5. Processor Activity for Example 3**

9-6

---

## Page 196

# Instruction Cache Benefits

Note that once the instructions are in the cache, the original location in external memory is no longer a factor in timing.

Figure 9-5 illustrates the benefits of the instruction cache. The total number of clock cycles is reduced from 16 to 12 clocks. Since the instructions are resident in the cache, the instruction prefetch activity does not require the bus controller to perform external bus cycles. Prefetch occurs with no delay, and subsequently, the bus controller is idle more often.

Such idle clock cycles are useful in MC68020 systems that require wait states when accessing external memory. This is illustrated by the fourth example in Figure 9-6 with the following assumptions:

1. The data bus is 32 bits,
2. The cache is enabled and instructions are in the cache, and
3. Memory access occur with one wait state.

| Clock                       | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 |
|-----------------------------|---|---|---|---|---|---|---|---|---|----|----|----|----|----|
| Bus Activity                |   |   |   |   |   |   |   |   |   |    |    |    |    |    |
|                             | Write |   |   |   |   |   | Read |   |   |    |    |    | Write |    |
| Bus Controller              | Idle | Write to (A1) |   |   |   |   | Read from (A1) |   |   | Write to -(A2) |    |
| Sequencer                   |     | Perform MOVE #1 | Perform ADD #2 | Calculate Source EA MOVE #3 | Calculate Destination EA MOVE #3 | Perform MOVE #3 | Perform ADD #4 |
| Instruction Execution Time  | MOVE.L D4,(A1)+      |                 | MOVE.L (A1), -(A2)          |                                    |                 |                 |
| Clock Count                 | -------------- (5) --------------- | -------------------- (8) -------------------- |

**Legend**

1. MOVE.L D4,(A1)+
2. ADD.L D4,D5
3. MOVE.L (A1), -(A2)
4. ADD.L D5,D6

*Figure 9-6. Processor Activity for Example 4*

---

## Page 197

Figure 9-6 shows the same instruction stream executing with four clocks for every read and write. The idle bus cycles coincide with the wait states of the memory access, so the total execution time is only 13 clocks.

These examples demonstrate the complexity of instruction timing calculation for the MC68020. It is impossible to anticipate individual instruction timing as an absolute number of clock cycles due to the dependency of overlap on the instruction sequence and alignment, as well as the number of wait states in memory. This can be seen by comparing individual and composite time for Figure 9-3 through 9-6. These instruction timings are compared in Table 9-1, where timing varies for each instruction as the context varies.

### Table 9-1. Example Instruction Stream Execution Comparison

| Instruction | Example 1 (Odd Alignment) | Example 2 (Even Alignment) | Example 3 (Cache) | Example 4 (Cache With Wait States) |
|-------------|---------------------------|---------------------------|-------------------|----------------------------------|
| #1) MOVE.L  D4,(A1)+ | 6 | 4 | 4 | 5 |
| #2) ADD.L   D4,D5    | 0 | 3 | 0 | 0 |
| #3) MOVE.L  (A1),-(A2) | 9 | 6 | 7 | 8 |
| #4) ADD.L   D5,D6    | 1 | 3 | 1 | 0 |
| **Total Clock Cycles** | **16** | **16** | **12** | **13** |

## 9.2 INSTRUCTION TIMING TABLES

The instruction times below include the following assumptions about the MC68020 system:

1) All operands are long word aligned as is the stack,  
2) 32-bit data bus, and  
3) No wait state memory (3 cycle read/write).

There are three values given for each instruction and addressing mode:

1) The best case (BC) which reflects the time (in clocks) when the instruction is in the cache and benefits from maximum overlap due to other instructions.  
2) Cache-only-case (CC) when the instruction is in the cache but has no overlap, and  
3) Worst case (WC) when the instruction is not in cache or the cache is disabled and there is no instruction overlap.

The only instances for which the size of the operand has any effect are the instructions with immediate operands. Unless specified otherwise, immediate byte and word operands have identical execution times.

---

## Page 198

# Instruction Timings

Within each set or column of instruction timings are four sets of numbers, three of which are enclosed in parentheses. The outer number is the total number of clocks for the instruction. The first number inside the parentheses is the number of operand read cycles performed by the instruction. The second value inside parentheses is the number of instruction accesses performed by the instruction, including all prefetches to keep the instruction pipe filled. The third value within parentheses is the number of write cycles performed by the instruction. One example from the instruction timing table is:

```
        24 (2/3/0)
         ┌───────── Total Number of Clocks
         │
         ├───────── Number of Read Cycles
         │
         ├───────── Number of Instruction Access Cycles
         │
         └───────── Number of Write Cycles
```

The total number of bus activity clocks for the above example is derived in the following way:

- (2 Reads * 3 Clocks/Read) + (3 Instruction Accesses * 3 Clocks/Access)  
  + (0 Writes * 3 Clocks/Write) = 15 Clocks of Bus Activity

- 24 Total Clocks – 15 Clocks (Bus Activity) = 9 Internal Clocks

The example used here was taken from a worst-case “fetch effective address” time. The addressing mode was ([d32,B],[,I,d32). The same addressing mode under the best case entry in 17 (2/0/0). For the best case, there are no instruction accesses because the cache is enabled, and the sequencer does not have to go to external memory for the instruction words.

The first tables deal exclusively with fetching and calculating effective addresses and immediate operands. The tables are arranged in this manner because some instructions do not require effective address calculation or fetching. For example, the instruction CLR <ea> (found in the table under 9.2.11 Single Operand Instruction) only needs to have a calculated EA time added to its table entry because no fetch of an operand is required. This instruction only writes to memory or a register. Some instructions use specific addressing modes which exclude timing for calculation or fetching of an operand. When these instances arise, they are footnoted to indicate which other tables are needed in the timing calculation.

The MOVE instruction timing tables include all necessary timing for extension word fetch, address calculation, and operand fetch.

The instruction timing tables are used to calculate a best case and worst case bounds for some target instruction stream. Calculating exact timing from the timing tables is impossible because the tables cannot anticipate how the combination of factors will influence every particular sequence of instructions. This is illustrated by comparing the observed instruction timing from the prior four examples with instruction timing derived from the instruction timing tables.

---

## Page 199

# Instruction Timings from Timing Tables

Table 9-2 shows the original instruction stream and the corresponding clock timing from the appropriate timing tables for the best case (BC), cache only case (CC), and worst case (WC).

## Table 9-2. Instruction Timings from Timing Tables

| Instruction     | Best Case | Cache Case | Worst Case |
|-----------------|-----------|------------|------------|
| #1) MOVE.L  D4,(A1)+ | 4         | 4          | 6          |
| #2) ADD.L  D4,D5     | 0         | 2          | 3          |
| #3) MOVE.L  (A1),-(A2) | 6       | 7          | 9          |
| #4) ADD.L  D5,D6     | 0         | 2          | 3          |
| **Total**       | **10**    | **15**     | **21**     |

Table 9-3 summarizes the observed instruction timings for the same instruction stream as executed according to the assumptions of the four examples. For each example, Table 9-3 shows which entry (BC/CC/WC) from the timing tables corresponds to the observed timing for each of the four instructions. Some of the observed instruction timings cannot be found in the timing tables and appear in Table 9-3 within parentheses in the most appropriate column. These occur when instruction execution overlap dynamically alters what would otherwise be a BC, CC, or WC timing.

## Table 9-3. Observed Instruction Timings

| Instruction       | Example 1 | Example 2 | Example 3 | Example 4 |
|-------------------|-----------|-----------|-----------|-----------|
|                   | BC CC WC  | BC CC WC  | BC CC WC  | BC CC WC  |
| #1) MOVE.L D4,(A1)+ | 6 4      | 4 0      |          | (5)       |
| #2) ADD.L D4,D5   | 0         |          | 3 0      | 0 0       |
| #3) MOVE.L (A1),-(A2) | 9 6    | 3 6      | 7        | (8)       |
| #4) ADD.L D5,D6   | (1)       |          | 3 (1)    | 0         |
| **Total**         | **(16)**  | **(16)**  | **(12)**  | **(13)**  |

Comparing Tables 9-2 and 9-3 demonstrates that calculation of instruction timing cannot be a simple lookup of only BC or only WC timings. Even when the assumptions are known and fixed, as in the four examples summarized in Table 9-3, the microprocessor can sometimes achieve best case timings under worst case assumptions.

Looking across the four examples in Table 9-3 for an individual instruction, it is difficult to predict which timing table entry is used, since the influence of instruction overlap may or may not improve the BC, WC, or CC timings. When looking at the observed instruction timings for one example, it is also difficult to determine which combination of BC/CC/WC timing is required. Just how the instruction stream will fit and run with cache enabled, how instructions are positioned in memory, and the degree of instruction overlap are factors that are impossible to be accounted for in all combinations of the timing tables.

Although the timing tables cannot accurately predict the instruction timing that would be observed when executing an instruction stream on the MC68020, the tables can be used to calculate best case and worst case bounds for instruction timing. Absolute instruction timing must be measured by using the microprocessor itself, to execute the target instruction stream.

---

## Page 200

# 9.2.1 Fetch Effective Address

The fetch effective address table indicates the number of clock periods needed for the processor to calculate and fetch the specified effective address. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Address Mode        | Best Case | Cache Case | Worst Case |
|--------------------|-----------|------------|------------|
| Dn                 | 0 (0/0/0) | 0 (0/0/0)  | 0 (0/0/0)  |
| An                 | 0 (0/0/0) | 0 (0/0/0)  | 0 (0/0/0)  |
| (An)               | 3 (1/0/0) | 4 (1/0/0)  | 4 (1/0/0)  |
| (An)+              | 4 (1/0/0) | 4 (1/0/0)  | 4 (1/0/0)  |
| -(An)              | 3 (1/0/0) | 5 (1/0/0)  | 5 (1/0/0)  |
| ([d16,An] or [d8,PC]) | 3 (1/0/0) | 5 (1/0/0)  | 6 (1/1/0)  |
| (xxx).W            | 3 (1/0/0) | 4 (1/0/0)  | 6 (1/1/0)  |
| (xxx).L            | 3 (1/0/0) | 4 (1/0/0)  | 7 (1/1/0)  |
| #<data>.B          | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| #<data>.W          | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| #<data>.L          | 0 (0/0/0) | 4 (0/0/0)  | 5 (1/1/0)  |
| (d16,An,Xn] or [d8,PC,Xn] | 4 (1/0/0) | 7 (1/0/0)  | 8 (1/1/0)  |
| ([d16,An,Xn] or [d16,PC,Xn]) | 4 (1/0/0) | 7 (1/0/0)  | 9 (1/1/0)  |
| (B)                | 4 (1/0/0) | 7 (1/0/0)  | 9 (1/1/0)  |
| (d16,B)            | 6 (1/0/0) | 9 (1/0/0)  | 12 (1/1/0) |
| (d32,B)            | 10 (1/0/0)| 13 (1/0/0) | 16 (1/2/0) |
| ([B],I)            | 9 (2/0/0) | 12 (2/0/0) | 13 (2/1/0) |
| ([B],I,d16)        | 11 (2/0/0)| 14 (2/0/0) | 16 (2/1/0) |
| ([B],I,d32)        | 11 (2/0/0)| 14 (2/0/0) | 17 (2/2/0) |
| ([d16,B],I)        | 11 (2/0/0)| 14 (2/0/0) | 16 (2/1/0) |
| ([d16,B],I,d16)    | 13 (2/0/0)| 16 (2/0/0) | 19 (2/2/0) |
| ([d16,B],I,d32)    | 13 (2/0/0)| 16 (2/0/0) | 20 (2/2/0) |
| ([d32,B],I)        | 15 (2/0/0)| 18 (2/0/0) | 20 (2/2/0) |
| ([d32,B],I,d16)    | 17 (2/0/0)| 20 (2/0/0) | 22 (2/2/0) |
| ([d32,B],I,d32)    | 17 (2/0/0)| 20 (2/0/0) | 24 (2/3/0) |

B = Base address; 0, An, PC, Xn, An + Xn, PC + Xn. Form does not affect timing.

I = Index; 0, Xn

NOTE: Xn cannot be in B and I at the same time. Scaling and size of Xn does not affect timing.

# 9.2.2 Fetch Immediate Effective Address

The fetch immediate effective address table indicates the number of clock periods needed for the processor to fetch the immediate source operand, and calculate and fetch the specified destination operand. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

---

## Page 201

# Technical Reference Table

| Address Mode                           | Best Case  | Cache Case | Worst Case  |
|----------------------------------------|------------|------------|-------------|
| \#< data >,W,Dn                        | 0 (0/0/0)  | 2 (0/0/0)  | 3 (0/1/0)   |
| \#< data >,L,Dn                        | 1 (0/0/0)  | 4 (0/0/0)  | 5 (0/1/0)   |
| \#< data >,W,\(An\)                    | 3 (1/0/0)  | 4 (1/0/0)  | 4 (1/1/0)   |
| \#< data >,L,\(An\)                    | 3 (1/0/0)  | 4 (1/0/0)  | 7 (1/1/0)   |
| \#< data >,W,\(An\)+                   | 4 (1/0/0)  | 6 (1/0/0)  | 7 (1/1/0)   |
| \#< data >,L,\(An\)+                   | 5 (1/0/0)  | 8 (1/0/0)  | 9 (1/1/0)   |
| \#< data >,W,-\(An\)                   | 3 (1/0/0)  | 5 (1/0/0)  | 6 (1/1/0)   |
| \#< data >,L,-\(An\)                   | 4 (1/0/0)  | 7 (1/0/0)  | 8 (1/1/0)   |
| \#< data >,W,\(\(An\)\)                | 3 (1/0/0)  | 5 (1/0/0)  | 7 (1/1/0)   |
| \#< data >,L,\(\(bd,An\)\)             | 4 (1/0/0)  | 7 (1/0/0)  | 10 (1/2/0)  |
| \#< data >,W,\(xxx.W\)                 | 3 (1/0/0)  | 5 (1/0/0)  | 7 (1/1/0)   |
| \#< data >,L,\(xxx.W\)                 | 4 (1/0/0)  | 7 (1/0/0)  | 10 (1/2/0)  |
| \#< data >,W,\(xxx.L\)                 | 3 (1/0/0)  | 6 (1/0/0)  | 10 (1/2/0)  |
| \#< data >,L,\(xxx.L\)                 | 4 (1/0/0)  | 8 (1/0/0)  | 12 (1/2/0)  |
| \#< data >,\#< data >,B.W              | 0 (0/0/0)  | 4 (0/0/0)  | 6 (0/2/0)   |
| \#< data >,W,\#< data >,B.W            | 1 (0/0/0)  | 6 (0/0/0)  | 8 (0/2/0)   |
| \#< data >,\#< data >,L                | 0 (0/0/0)  | 6 (0/0/0)  | 8 (0/2/0)   |
| \#< data >,L,\#< data >,L              | 1 (0/0/0)  | 8 (0/0/0)  | 10 (0/2/0)  |
| \#< data >,W,\(dg,An,Xn\) or \(dg,PC,Xn\) | 4 (1/0/0)  | 9 (1/0/0)  | 11 (1/2/0)  |
| \#< data >,L,\(dg,An,Xn\) or \(dg,PC,Xn\) | 5 (1/0/0)  | 11 (1/0/0) | 13 (1/2/0)  |
| \#< data >,W,\(d16,An,Xn\) or \(d16,PC,Xn\) | 4 (1/0/0)  | 9 (1/0/0)  | 12 (1/2/0)  |
| \#< data >,L,\(d16,An,Xn\) or \(d16,PC,Xn\) | 5 (1/0/0)  | 11 (1/0/0) | 15 (1/2/0)  |
| \#< data >,W,\(IB\)                    | 4 (1/0/0)  | 9 (1/0/0)  | 12 (1/2/0)  |
| \#< data >,L,\(IB\)                    | 5 (1/0/0)  | 11 (1/0/0) | 14 (1/2/0)  |
| \#< data >,W,\(\(bd,PC\)\)             | 10 (1/0/0) | 15 (1/0/0) | 19 (1/3/0)  |
| \#< data >,L,\(\(bd,PC\)\)             | 11 (1/0/0) | 17 (1/0/0) | 21 (1/3/0)  |
| \#< data >,W,\(dg,B\)                  | 8 (1/0/0)  | 11 (1/0/0) | 15 (1/2/0)  |
| \#< data >,W,\(d16,B\)                 | 6 (1/0/0)  | 11 (1/0/0) | 15 (1/2/0)  |
| \#< data >,L,\(d16,B\)                 | 7 (1/0/0)  | 13 (1/0/0) | 17 (1/2/0)  |
| \#< data >,W,\(d32,B\)                 | 10 (1/0/0) | 15 (1/0/0) | 19 (1/3/0)  |
| \#< data >,L,\(d32,B\)                 | 11 (1/0/0) | 17 (1/0/0) | 21 (1/3/0)  |
| \#< data >,L,\(IB\),I                  | 9 (2/0/0)  | 14 (2/0/0) | 16 (2/2/0)  |
| \#< data >,L,\(IB\),I                  | 10 (2/0/0) | 16 (2/0/0) | 18 (2/2/0)  |
| \#< data >,L,\(IB\),I,d16              | 11 (2/0/0) | 16 (2/0/0) | 19 (2/2/0)  |
| \#< data >,L,\(IB\),I,d16              | 12 (2/0/0) | 18 (2/0/0) | 21 (2/2/0)  |
| \#< data >,L,\(d16,B\),I,d32           | 11 (2/0/0) | 16 (2/0/0) | 20 (2/3/0)  |
| \#< data >,L,\(d16,B\),I               | 12 (2/0/0) | 18 (2/0/0) | 22 (2/3/0)  |
| \#< data >,L,\(d16,B\),I               | 12 (2/0/0) | 18 (2/0/0) | 21 (2/2/0)  |
| \#< data >,L,\(d16,B\),I               | 13 (2/0/0) | 18 (2/0/0) | 22 (2/3/0)  |
| \#< data >,L,\(d16,B\),I,d16           | 14 (2/0/0) | 20 (2/0/0) | 24 (2/3/0)  |
| \#< data >,L,\(d32,B\),I               | 15 (2/0/0) | 20 (2/0/0) | 23 (2/3/0)  |
| \#< data >,L,\(d32,B\),I               | 16 (2/0/0) | 22 (2/0/0) | 25 (2/3/0)  |
| \#< data >,L,\(d32,B\),I,d16           | 17 (2/0/0) | 22 (2/0/0) | 25 (2/3/0)  |
| \#< data >,L,\(d32,B\),I,d16           | 18 (2/0/0) | 24 (2/0/0) | 27 (2/3/0)  |
| \#< data >,L,\(d32,B\),I,d32           | 17 (2/0/0) | 22 (2/0/0) | 27 (2/4/0)  |
| \#< data >,L,\(d32,B\),I,d32           | 18 (2/0/0) | 24 (2/0/0) | 29 (2/4/0)  |

Note: Xn cannot be in B and I at the same time. Scaling and size of Xn do not affect timing.

B = Base address; 0, An, PC, Xn, An+Xn, PC + Xn. Form does not affect timing.

I = Index 0, Xn.

---

## Page 202

# 9.2.3 Calculate Effective Address

The calculate effective address table indicates the number of clock periods needed for the processor to calculate the specified effective address. Fetch time is only included for the first level of indirection on memory indirect addressing modes. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Address Mode               | Best Case | Cache Case | Worst Case |
|----------------------------|-----------|------------|------------|
| Dn                         | 0 (0/0/0) | 0 (0/0/0)  | 0 (0/0/0)  |
| An                         | 0 (0/0/0) | 0 (0/0/0)  | 0 (0/0/0)  |
| (An)                       | 2 (0/0/0) | 2 (0/0/0)  | 2 (0/0/0)  |
| (An)+                      | 2 (0/0/0) | 2 (0/0/0)  | 2 (0/0/0)  |
| -(An)                      | 2 (0/0/0) | 2 (0/0/0)  | 2 (0/0/0)  |
| (d16,An) or (d16,PC)       | 2 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| <data>,W                   | 2 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| <data>,L                   | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| (d8,An,Xn) or (d8,PC,Xn)   | 4 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| (d8,An,Xn) or (d16,PC,Xn)  | 3 (0/0/0) | 6 (0/0/0)  | 7 (0/1/0)  |
| (BI)                       | 3 (0/0/0) | 6 (0/0/0)  | 7 (0/1/0)  |
| (d16,B)                    | 5 (0/0/0) | 8 (0/0/0)  | 10 (0/1/0) |
| ([d32,B])                  | 9 (0/0/0) | 12 (0/0/0) | 15 (0/2/0) |
| ([I])                      | 8 (1/0/0) | 11 (1/0/0) | 12 (1/1/0) |
| ([BI,I,d8])                | 10 (1/0/0)| 13 (1/0/0) | 16 (1/1/0) |
| ([BI],d32)                 | 10 (1/0/0)| 13 (1/0/0) | 16 (1/2/0) |
| ([d16,B],I)                | 10 (1/0/0)| 13 (1/0/0) | 15 (1/1/0) |
| ([d16,B],I,d16)            | 12 (1/0/0)| 15 (1/0/0) | 18 (1/2/0) |
| ([d16,B],d32)              | 12 (1/0/0)| 15 (1/0/0) | 19 (1/2/0) |
| ([d32,B],I)                | 14 (1/0/0)| 17 (1/0/0) | 19 (1/2/0) |
| ([d32,B],I,d8)             | 16 (1/0/0)| 19 (1/0/0) | 21 (1/2/0) |
| ([d32,B],d32)              | 16 (1/0/0)| 19 (1/0/0) | 24 (1/3/0) |

B = Base address; 0, An, PC, Xn, An+Xn, PC+Xn. Form does not affect timing.

I = Index; 0, Xn

NOTE: Xn cannot be in B and I at the same time. Scaling and size of Xn does not affect timing.

# 9.2.4 Calculate Immediate Effective Address

The calculate immediate effective address table indicates the number of clock periods needed for the processor to fetch the immediate source operand and calculate the specified destination effective address. Fetch time is only included for the first level of indirection on memory indirect addressing modes. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

---

## Page 203

# Timing Information

| Address Mode                          | Best Case | Cache Case | Worst Case |
|---------------------------------------|-----------|------------|------------|
| #<data>,W,Dn                          | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| #<data>,L,Dn                          | 1 (0/0/0) | 4 (0/0/0)  |  5 (0/1/0) |
| #<data>,W,(An)                        |  0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| #<data>,L,(An)                        |  1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| #<data>,W,(An)+                       |  2 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| #<data>,L,(An)+                       |  3 (0/0/0) | 6 (0/0/0)  | 7 (0/1/0)  |
| #<data>,W,-(An)                       |  1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| #<data>,L,-(An)                       |  3 (0/0/0) | 6 (0/0/0)  | 8 (0/2/0)  |
| #<data>,W,(bd,An)                     | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| #<data>,L,(bd,An)                     | 3 (0/0/0) | 6 (0/0/0)  | 8 (0/2/0)  |
| #<data>,W,[xxx].W                     | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| #<data>,L,[xxx].W                     | 3 (0/0/0) | 6 (0/0/0)  | 8 (0/2/0)  |
| #<data>,W,[xxxx].L                    | 2 (0/0/0) | 4 (0/0/0)  | 6 (0/2/0)  |
| #<data>,L,[xxxx].L                    | 3 (0/0/0) | 8 (0/0/0)  | 10 (0/2/0) |
| #<data>,W,(d8,An,Xn) or (d8,PC,Xn)    | 0 (0/0/0) | 6 (0/0/0)  | 8 (0/2/0)  |
| #<data>,L,(d8,An,Xn) or (d8,PC,Xn)    | 2 (0/0/0) | 8 (0/0/0)  | 10 (0/2/0) |
| #<data>,W,(d16,An,Xn) or (d16,PC,Xn)  | 3 (0/0/0) | 8 (0/0/0)  | 10 (0/2/0) |
| #<data>,L,(d16,An,Xn) or (d16,PC,Xn)  | 4 (0/0/0) | 10 (0/0/0) | 12 (0/2/0) |
| #<data>,W,(B)                         | 3 (0/0/0) | 8 (0/0/0)  | 10 (0/2/0) |
| #<data>,L,(B)                         | 4 (0/0/0) | 10 (0/0/0) | 12 (0/2/0) |
| #<data>,W,(bd,PC)                     | 9 (0/0/0) | 14 (0/0/0) | 18 (0/3/0) |
| #<data>,L,(bd,PC)                     | 10 (0/0/0)| 16 (0/0/0) | 20 (0/3/0) |
| #<data>,W,(d16,B)                     | 5 (0/0/0) | 10 (0/0/0) | 13 (0/2/0) |
| #<data>,L,(d16,B)                     | 6 (0/0/0) | 12 (0/0/0) | 15 (0/2/0) |
| #<data>,W,(d32,B)                     | 10 (0/0/0)| 14 (0/0/0) | 18 (0/3/0) |
| #<data>,L,(d32,B)                     | 11 (0/0/0)| 16 (0/0/0) | 20 (0/3/0) |
| #<data>,W,[d16,B],I                   | 9 (1/0/0) | 13 (1/0/0) | 15 (1/1/0) |
| #<data>,L,[d16,B],I                   | 11 (0/0/0)| 15 (1/0/0) | 17 (1/1/0) |
| #<data>,W,[d8,B,I,d16]                | 10 (0/0/0)| 15 (1/0/0) | 18 (1/2/0) |
| #<data>,L,[d8,B,I,d16]                | 11 (1/0/0)| 17 (1/0/0) | 20 (1/2/0) |
| #<data>,W,[d8,I,d32]                  | 10 (0/0/0)| 15 (1/0/0) | 19 (1/3/0) |
| #<data>,L,[d8,I,d32]                  | 11 (0/0/0)| 17 (1/0/0) | 21 (1/3/0) |
| #<data>,W,[bd,I,d32]                  | 11 (0/0/0)| 15 (1/0/0) | 18 (1/2/0) |
| #<data>,L,[bd,I,d32]                  | 11 (0/0/0)| 17 (1/0/0) | 20 (1/2/0) |
| #<data>,W,[d16,B,I],d16]              | 12 (1/0/0)| 17 (1/0/0) | 21 (1/3/0) |
| #<data>,L,[d16,B,I],d16]              | 13 (1/0/0)| 19 (1/0/0) | 23 (1/3/0) |
| #<data>,W,[d16,B],d32]                | 12 (1/0/0)| 17 (1/0/0) | 22 (1/3/0) |
| #<data>,L,[d16,B],d32]                | 13 (1/0/0)| 19 (1/0/0) | 24 (1/3/0) |
| #<data>,W,[d32,B,I]                   | 14 (1/0/0)| 19 (1/0/0) | 22 (1/3/0) |
| #<data>,L,[d32,B,I]                   | 15 (1/0/0)| 21 (1/0/0) | 24 (1/3/0) |
| #<data>,W,[d32,B,I],d16]              | 16 (1/0/0)| 21 (1/0/0) | 24 (1/3/0) |
| #<data>,L,[d32,B,I],d16]              | 17 (1/0/0)| 23 (1/0/0) | 26 (1/3/0) |
| #<data>,W,[d32,B,I],d32]              | 16 (1/0/0)| 21 (1/0/0) | 24 (1/3/0) |
| #<data>,L,[d32,B,I],d32]              | 17 (1/0/0)| 23 (1/0/0) | 29 (1/3/0) |

**Note:**  
- B = Base address; Dn, An, PC, Xn, An+Xn, PC+Xn. Form does not affect timing.  
- I = Index; 0, Xn  
- Xn cannot be in B and I at the same time. Scaling and size of Xn does not affect timing.

---

## Page 204

# 9.2.5 Jump Effective Address

The jump effective address table indicates the number of clock periods needed for the processor to calculate and jump to the specified effective address. Fetch time is only included for the first level of indirection on memory indirect addressing modes. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Address Mode            | Best Case | Cache Case | Worst Case |
|-------------------------|-----------|------------|------------|
| (An)                    | 0 (0/0/0) | 2 (0/0/0)  | 2 (0/0/0)  |
| (d16, An)               | 1 (0/0/0) | 4 (0/0/0)  | 4 (0/0/0)  |
| (xxx).W                 | 1 (0/0/0) | 4 (0/0/0)  | 4 (0/0/0)  |
| (xxx).L                 | 0 (0/0/0) | 2 (0/0/0)  | 2 (0/0/0)  |
| (dg, An, Xn) or (dg, PC, Xn) | 3 (0/0/0) | 6 (0/0/0)  | 6 (0/0/0)  |
| (d16, An, Xn) or (d16, PC, Xn) | 3 (0/0/0) | 6 (0/0/0)  | 6 (0/0/0)  |
| (B)                     | 3 (0/0/0) | 6 (0/0/0)  | 6 (0/0/0)  |
| (B, dg)                 | 5 (0/0/0) | 8 (0/0/0)  | 8 (0/1/0)  |
| (B, d32)                | 9 (0/0/0) | 12 (0/0/0) | 12 (0/1/0) |
| ([B], I)                | 8 (1/0/0) | 11 (0/0/0) | 11 (1/1/0) |
| ([B, I], d16)           | 10 (1/0/0) | 13 (1/0/0) | 14 (1/1/0) |
| ([B, I], d32)           | 10 (1/0/0) | 13 (1/0/0) | 14 (1/1/0) |
| ([d16, B], I)           | 10 (1/0/0) | 13 (1/0/0) | 14 (1/1/0) |
| ([d16, B], I, d16)      | 12 (1/0/0) | 15 (1/0/0) | 17 (1/1/0) |
| ([d16, B], I, d32)      | 12 (1/0/0) | 15 (1/0/0) | 17 (1/1/0) |
| ([d32, B], I)           | 14 (1/0/0) | 17 (1/0/0) | 19 (2/1/0) |
| ([d32, B], I, d16)      | 16 (1/0/0) | 19 (1/0/0) | 21 (1/2/0) |
| ([d32, B], I, d32)      | 16 (1/0/0) | 19 (1/0/0) | 23 (1/3/0) |

B = Base address; 0, An, PC, Xn, An+Xn, PC+Xn. Form does not affect timing.

I = Index; 0, Xn

NOTE: Xn cannot be in B and I at the same time. Scaling and size of Xn does not affect timing.

# 9.2.6 MOVE Instruction

The MOVE instruction timing table indicates the number of clock periods needed for the processor to fetch, calculate, and perform the MOVE with the specified source and destination effective addresses, including both levels of indirection on memory indirect addressing modes. No additional tables are needed to calculate the total effective execution time for the MOVE instruction. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

---

## Page 205

# BEST CASE

| Source Address Mode | Destination       |                    |                    |                    |                    |                    |           |
|---------------------|-------------------|--------------------|--------------------|--------------------|--------------------|--------------------|-----------|
|                     | An                | Dn                 | (An)               | (An)+              | –(An)              | (d16,An)           | (xxx).W   | (xxx).L   |
| Rn                  |                   |                    |                    |                    |                    |                    |           |
| #<data>.B,W         | 0/0/0             | 0/0/0              | 3/0/0/1            | 4/0/0/1            | 3/0/0/1            | 3/0/0/1            | 3/0/0/1   | 5/0/0/1   |
| #<data>.L           | 0/0/0             | 0/0/0              | 3/0/0/1            | 4/0/0/1            | 3/0/0/1            | 3/0/0/1            | 3/0/0/1   | 5/0/0/1   |
| (An)                | 3/0/0/1           | 3/0/0/0            | 6/1/0/1            | 6/1/0/0/1          | 6/1/0/0/1          | 6/1/0/0/1          | 8/1/0/1   | 8/1/0/1   |
| (An)+               | 4/1/0/0           | 4/1/0/0            | 7/1/0/1            | 7/1/0/1            | 7/1/0/1            | 7/1/0/1            | 9/1/0/1   | 9/1/0/1   |
| –(An)               | 3/1/0/0           | 3/1/0/0            | 6/1/0/1            | 6/1/0/0/1          | 6/1/0/0/1          | 6/1/0/0/1          | 8/1/0/1   | 8/1/0/1   |
| (d16,An) or (d16,PC) | 3/1/0/0           | 3/1/0/0            | 6/1/0/1            | 6/1/0/0/1          | 6/1/0/0/1          | 6/1/0/0/1          | 8/1/0/1   | 8/1/0/1   |
| (xxx).W             | 3/1/0/0           | 3/1/0/0            | 6/1/0/1            | 6/1/0/0/1          | 6/1/0/0/1          | 6/1/0/0/1          | 8/1/0/1   | 8/1/0/1   |
| (xxx).L             | 3/1/0/0           | 3/1/0/0            | 6/1/0/1            | 6/1/0/0/1          | 6/1/0/0/1          | 6/1/0/0/1          | 8/1/0/1   | 8/1/0/1   |
| (d8,An,Xn) or (d8,PC,Xn) | 4/1/0/0       | 4/1/0/0            | 7/1/0/1            | 7/1/0/1            | 7/1/0/1            | 7/1/0/1            | 9/1/0/1   | 9/1/0/1   |
| (d16,An,Xn) or (d16,PC,Xn) | 4/1/0/0     | 4/1/0/0            | 7/1/0/1            | 7/1/0/1            | 7/1/0/1            | 7/1/0/1            | 9/1/0/1   | 9/1/0/1   |
| (B)                 | 4/1/0/0           | 4/1/0/0            | 7/1/0/1            | 7/1/0/1            | 7/1/0/1            | 7/1/0/1            | 9/1/0/1   | 9/1/0/1   |
| (d16,B)             | 6/1/0/0/1         | 6/1/0/0/1          | 9/1/0/1            | 9/1/0/1            | 9/1/0/1            | 9/1/0/1            | 11/0/0/0  | 11/0/0/0  |
| (d32,B)             | 10/0/0/1          | 10/0/0/0           | 13/0/0/1           | 13/0/0/0           | 13/0/0/0           | 13/0/0/0           | 15/1/0/1  | 15/1/0/1  |
| ([B],I)             | 9/2/0/0           | 9/2/0/0            | 12/2/0/1           | 12/2/0/0/1         | 12/2/0/0/1         | 12/2/0/0/1         | 14/2/0/0  | 14/2/0/0  |
| ([B],I,d16)         | 11/2/0/0          | 11/2/0/0           | 14/2/0/1           | 14/2/0/0/1         | 14/2/0/0/1         | 14/2/0/0/1         | 16/2/0/0  | 16/2/0/0  |
| ([B].d32)           |                   |                    |                    |                    |                    |                    |           |
| ([d16,B],I)         | 11/2/0/0          | 11/2/0/0           | 14/2/0/1           | 14/2/0/0/1         | 14/2/0/0/1         | 14/2/0/0/1         | 16/2/0/0  | 16/2/0/0  |
| ([d16,B],I,d16)     | 13/2/0/0          | 13/2/0/0           | 16/2/0/1           | 16/2/0/0/1         | 16/2/0/0/1         | 16/2/0/0/1         | 18/2/0/0  | 18/2/0/1  |
| ([d32,B],I)         | 15/2/0/0          | 15/2/0/0           | 18/2/0/1           | 18/2/0/0/1         | 18/2/0/0/1         | 18/2/0/0/1         | 20/2/0/0  | 20/2/0/1  |
| ([d32,B],I,d16)     | 17/2/0/0          | 17/2/0/0           | 20/2/0/1           | 20/2/0/0/1         | 20/2/0/0/1         | 20/2/0/0/1         | 22/2/0/0  | 22/2/0/1  |

# BEST CASE (Continued)

| Source Address Mode | Destination           |                    |                    |                    |                    |                    |          |
|---------------------|-----------------------|--------------------|--------------------|--------------------|--------------------|--------------------|----------|
|                     | (d8,An,Xn)            | (d16,An,Xn)        | (B)                | (d16,B)            | (d32,B)            | ([B],I)            | ([B],I,d16) |
| Rn                  |                       |                    |                    |                    |                    |                    |          |
| #<data>.B,W         | 4/0/0/1               | 6/0/0/1            | 5/0/0/1            | 7/0/0/1            | 11/0/0/0           | 9/1/0/1            | 11/0/1/0  |
| #<data>.L           | 4/0/0/1               | 6/0/0/1            | 5/0/0/1            | 7/0/0/1            | 11/0/0/0           | 9/1/0/1            | 11/0/1/0  |
| (An)                | 8/1/0/1               | 11/0/1/0           | 9/1/0/1            | 11/1/0/0           | 15/1/0/0           | 13/2/0/0           | 14/2/0/0  |
| (An)+               | 9/1/0/0               | 11/1/0/1           | 10/1/0/1           | 11/1/0/0           | 15/1/0/0           | 13/2/0/0           | 14/2/0/0  |
| –(An)               | 8/1/0/1               | 11/0/1/0           | 9/1/0/1            | 11/1/0/0           | 15/1/0/0           | 13/2/0/0           | 14/2/0/0  |
| (d16,An) or (d16,PC) | 8/1/0/1              | 10/1/0/0/1         | 9/1/0/1            | 11/1/0/0           | 15/1/0/0           | 13/2/0/0           | 15/2/0/0  |
| (xxx).W             | 8/1/0/1               | 11/0/1/0           | 9/1/0/1            | 11/1/0/0           | 15/1/0/0           | 13/2/0/0           | 15/2/0/0  |
| (xxx).L             | 8/1/0/1               | 10/1/0/0/1         | 9/1/0/1            | 11/1/0/0           | 15/1/0/0           | 13/2/0/0           | 15/2/0/0  |
| (d8,An,Xn) or (d8,PC,Xn) | 9/1/0/1         | 11/0/1/0           | 10/1/0/1           | 12/1/0/0/1         | 16/1/0/0           | 14/2/0/1           | 16/2/0/1  |
| (d16,An,Xn) or (d16,PC,Xn) | 9/1/0/1       | 11/0/1/0           | 10/1/0/1           | 12/1/0/0/1         | 16/1/0/0           | 14/2/0/1           | 17/2/0/0  |
| (B)                 | 9/1/0/1               | 11/0/1/0           | 10/1/0/1           | 12/1/0/0/1         | 16/1/0/0           | 14/2/0/1           | 17/2/0/0  |
| (d16,B)             | 11/0/1/0              | 13/1/0/1           | 12/1/0/1           | 14/1/0/0/1         | 18/1/0/0           | 16/2/0/1           | 19/2/0/1  |
| (d32,B)             | 15/0/1/0              | 17/0/1/0           | 16/0/1/0           | 18/0/1/0           | 22/0/1/0           | 20/0/1/0           | 22/0/1/0  |
| ([B],I)             | 14/2/0/1              | 16/2/0/1           | 12/2/0/1           | 17/2/0/0/1         | 21/2/0/0           | 20/2/0/1           | 22/2/0/1  |
| ([B],I,d16)         | 16/2/0/1              | 18/2/0/1           | 14/2/0/1           | 19/2/0/0/1         | 23/2/0/0           | 24/2/0/1           | 27/2/0/0  |
| ([B],I,d32)         | 22/0/1/0              | 26/0/1/0           | 24/0/1/0           | 27/0/0/0           | 31/0/1/0           | 29/0/0/1           | 31/0/0/0  |
| ([d16,B],I)         | 16/2/0/1              | 18/2/0/1           | 14/2/0/1           | 18/1/0/1           | 22/1/0/1           | 23/0/3/0           | 25/3/0/1  |
| ([d16,B],I,d16)     | 20/2/0/1              | 22/2/0/1           | 20/2/0/1           | 21/2/0/1           | 25/2/0/1           | 23/0/3/0           | 25/3/0/1  |
| ([d32,B],I)         | 22/2/0/1              | 24/0/2/0/1         | 25/0/2/0/1         | 27/0/2/0/1         | 29/0/2/0/1         | 27/0/3/0/1         | 29/3/0/1  | 30/3/0/1  |

9-16

---

## Page 206

# BEST CASE (Concluded)

| Source Address Mode | Destination |
|---------------------|-------------|
|                     | {[d16,B],l} | {[d16,B],l,d16} | {[d16,B],l,d32} | {[d16,B],ll} | {[d32,B],l} | {[d32,B],l,d16} | {[d32,B],l,d32} |
| Rn                  | 11 (1/0/1)  | 13 (1/0/1)      | 14 (1/0/1)      | 15 (1/0/1)  | 17 (1/0/1)  | 17 (1/0/1)      | 18 (1/0/1)      |
| f < data >,B,W      | 11 (1/0/1)  | 13 (1/0/1)      | 14 (1/0/1)      | 15 (1/0/1)  | 17 (1/0/1)  | 17 (1/0/1)      | 18 (1/0/1)      |
| f < data >,L        | 11 (1/0/1)  | 13 (1/0/1)      | 14 (1/0/1)      | 15 (1/0/1)  | 17 (1/0/1)  | 17 (1/0/1)      | 18 (1/0/1)      |
| (An)                | 15 (2/0/1)  | 17 (1/0/1)      | 18 (2/0/1)      | 19 (2/0/1)  | 21 (2/0/1)  | 22 (1/0/1)      | 22 (2/0/1)      |
| (An)+               | 16 (2/0/1)  | 18 (2/0/1)      | 19 (2/0/1)      | 20 (2/0/1)  | 21 (2/0/1)  | 23 (2/0/1)      | 23 (2/0/1)      |
| -(An)               | 15 (2/0/1)  | 17 (2/0/1)      | 18 (2/0/1)      | 19 (2/0/1)  | 20 (2/0/1)  | 21 (2/0/1)      | 22 (2/0/1)      |
| {d16,An} or {d16,PC}| 15 (2/0/1)  | 17 (2/0/1)      | 18 (2/0/1)      | 19 (2/0/1)  | 20 (2/0/1)  | 21 (2/0/1)      | 22 (2/0/1)      |
| {xxx}.W             | 15 (2/0/1)  | 17 (2/0/1)      | 18 (2/0/1)      | 19 (2/0/1)  | 21 (2/0/1)  | 22 (2/0/1)      | 22 (2/0/1)      |
| {xxx}.L             | 15 (2/0/1)  | 17 (2/0/1)      | 18 (2/0/1)      | 19 (2/0/1)  | 21 (2/0/1)  | 22 (2/0/1)      | 22 (2/0/1)      |
| {d8,An,Xn} or {d8,PC,Xn}| 16 (2/0/1) | 18 (2/0/1)  | 19 (2/0/1)  | 20 (2/0/1)  | 23 (2/0/1)  | 23 (2/0/1)  | 23 (2/0/1)  |
| {d16,An,Xn} or {d16,PC,Xn}| 16 (2/0/1) | 18 (2/0/1)  | 19 (2/0/1)  | 20 (2/0/1)  | 22 (0/1/1)  | 22 (0/1/1)  | 23 (0/0/1)  |
| ([B])               | 16 (2/0/1)  | 18 (2/0/1)      | 19 (2/0/1)      | 20 (2/0/1)  | 22 (0/1/1)  | 22 (0/1/1)      | 23 (0/0/1)      |
| d16,[B]             | 18 (2/0/0)  | 20 (2/0/0)      | 21 (2/0/0)      | 22 (0/0/1)  | 22 (0/0/1)  | 23 (0/0/1)      | 23 (0/0/1)      |
| d32,B               | 22 (2/0/1)  | 24 (2/0/1)      | 25 (2/0/1)      | 26 (2/0/1)  | 27 (0/1/1)  | 29 (0/0/1)      | 29 (0/1/1)      |
| ([B]),l             | 21 (3/0/1)  | 23 (0/0/1)      | 24 (0/0/1)      | 25 (0/0/1)  | 26 (0/0/1)  | 27 (0/0/1)      | 28 (0/0/1)      |
| ([B],l,d16)         | 23 (0/0/1)  | 25 (3/0/1)      | 26 (3/0/1)      | 27 (3/0/1)  | 28 (3/0/1)  | 29 (3/0/1)      | 30 (3/0/1)      |
| ([d8],d32)          | 23 (0/1/1)  | 25 (3/0/1)      | 26 (3/0/1)      | 27 (3/0/1)  | 28 (3/0/1)  | 29 (3/0/1)      | 30 (3/0/1)      |
| {[d16,B],l}         | 23 (0/1/0)  | 25 (3/0/1)      | 26 (3/0/1)      | 27 (3/0/1)  | 29 (3/0/1)  | 31 (3/0/1)      | 33 (0/1/1)      |
| {[d16,B],l,d16}     | 25 (0/0/1)  | 27 (3/0/1)      | 28 (3/0/1)      | 29 (3/0/1)  | 31 (3/0/1)  | 32 (3/0/1)      | 33 (3/0/1)      |
| {[d16,B],l,d32}     | 25 (3/0/1)  | 27 (3/0/1)      | 28 (3/0/1)      | 29 (3/0/1)  | 31 (3/0/1)  | 33 (3/0/1)      | 34 (3/0/1)      |
| {[d32,B],l}         | 27 (3/0/1)  | 29 (3/0/1)      | 30 (3/0/1)      | 31 (3/0/1)  | 33 (3/0/1)  | 34 (3/0/1)      | 35 (3/0/1)      |
| {[d32,B],l,d16}     | 28 (3/0/1)  | 30 (3/0/1)      | 31 (3/0/1)      | 32 (3/0/1)  | 33 (3/0/1)  | 35 (3/0/1)      | 36 (3/0/1)      |
| {[d32,B],l,d32}     | 29 (3/0/1)  | 31 (3/0/1)      | 32 (3/0/1)      | 33 (3/0/1)  | 34 (3/0/1)  | 35 (3/0/1)      | 36 (3/0/1)      |

# CACHE CASE

| Source Address Mode | Destination |
|---------------------|-------------|
|                     | An          | Dn          | (An)      | (An)+         | -(An)        | {d16,An} or {d16,PC} | {xxx}.W      | {xxx}.L         |
| Rn                  | 2 (0/0/0)   | 2 (0/0/0)   | 3 (0/0/1) | 4 (0/0/1)     | 4 (0/0/1)    | 4 (0/0/1)            | 4 (0/0/1)    | 6 (0/0/1)       |
| f < data >,B,W      | 4 (0/0/0)   | 4 (0/0/0)   | 6 (0/0/1) | 6 (0/0/1)     | 7 (0/0/1)    | 7 (0/0/1)            | 8 (0/0/1)    | 8 (0/0/1)       |
| f < data >,L        | 6 (0/0/0)   | 6 (0/0/0)   | 8 (0/0/1) | 8 (0/0/1)     | 9 (0/0/1)    | 9 (0/0/1)            | 9 (1/0/0)    | 10 (1/0/0)      |
| (An)                | 6 (1/0/0)   | 6 (1/0/0)   | 7 (1/0/0) | 7 (1/0/0)     | 7 (1/0/0)    | 7 (1/0/0)            | 7 (1/0/0)    | 9 (1/0/0)       |
| (An)+               | 7 (1/0/0)   | 7 (1/0/0)   | 8 (1/0/1) | 8 (1/0/1)     | 8 (1/0/1)    | 8 (1/0/1)            | 8 (1/0/1)    | 10 (1/0/1)      |
| -(An)               | 7 (1/0/0)   | 7 (1/0/0)   | 8 (1/0/1) | 8 (1/0/1)     | 8 (1/0/1)    | 8 (1/0/1)            | 8 (1/0/1)    | 10 (1/0/1)      |
| {d16,An} or {d16,PC}| 6 (1/0/0)   | 6 (1/0/0)   | 7 (1/0/0) | 7 (1/0/1)     | 7 (1/0/1)    | 7 (1/0/1)            | 9 (1/0/1)    | 11 (1/0/1)      |
| {xxx}.W             | 6 (1/0/0)   | 6 (1/0/0)   | 7 (1/0/1) | 7 (1/0/1)     | 7 (1/0/1)    | 7 (1/0/1)            | 11 (1/0/1)   | 12 (1/0/1)      |
| {xxx}.L             | 6 (1/0/0)   | 6 (1/0/0)   | 7 (1/0/1) | 7 (1/0/1)     | 7 (1/0/1)    | 7 (1/0/1)            | 10 (1/0/1)   | 12 (1/0/1)      |
| {d8,An,Xn} or {d8,PC,Xn}| 9 (1/0/0)| 9 (1/0/0)  | 10 (1/0/1)| 10 (1/0/1)    | 10 (1/0/1)  | 10 (1/0/1)           | 10 (1/0/1)   | 12 (1/0/1)      |
| {d16,An,Xn} or {d16,PC,Xn}| 9 (1/0/0)| 9 (1/0/0)  | 10 (1/0/1)| 11 (0/1/0)   | 11 (0/1/0)  | 11 (0/1/0)           | 12 (1/0/1)   | 14 (1/0/1)      |
| ([B])               | 11 (1/0/0)  | 11 (0/0/0)  | 12 (1/0/1)| 12 (1/0/1)    | 12 (1/0/1)  | 12 (1/0/1)           | 12 (1/0/1)   | 14 (1/0/1)      |
| d16,B               | 15 (1/0/0)  | 15 (0/0/0)  | 16 (1/0/1)| 16 (1/0/1)    | 16 (1/0/1)  | 15 (0/1/1)           | 16 (0/1/1)   | 16 (0/1/1)      |
| d32,B               | 17 (2/0/0)  | 17 (2/0/0)  | 17 (2/0/0)| 18 (2/0/0)    | 18 (2/0/0)  | 19 (2/0/0)           | 18 (2/0/0)   | 19 (2/0/0)      |
| ([B]),l             | 14 (2/0/0)  | 14 (2/0/0)  | 15 (2/0/1)| 15 (2/0/1)    | 15 (2/0/1)  | 15 (2/0/1)           | 16 (2/0/1)   | 17 (2/0/1)      |
| ([B],l,d16)         | 16 (2/0/0)  | 16 (2/0/0)  | 17 (2/0/1)| 17 (2/0/1)    | 17 (2/0/1)  | 17 (2/0/1)           | 16 (2/0/1)   | 19 (2/0/1)      |
| ([B],l,d32)         | 22 (2/0/0)  | 22 (0/0/0)  | 23 (0/2/0)| 23 (0/2/0)    | 23 (0/2/0)  | 23 (0/2/0)           | 23 (0/2/0)   | 25 (0/2/0)      |
| {[d16,B],l}         | 18 (2/0/0)  | 18 (2/0/0)  | 19 (2/0/1)| 19 (2/0/1)    | 19 (2/0/1)  | 19 (2/0/1)           | 20 (2/0/1)   | 21 (2/0/1)      |
| {[d16,B],l,d16}     | 18 (2/0/0)  | 18 (2/0/0)  | 19 (2/0/1)| 19 (2/0/1)    | 19 (2/0/1)  | 19 (2/0/1)           | 19 (2/0/1)   | 21 (2/0/1)      |
| {[d16,B],l,d32}     | 18 (2/0/0)  | 18 (2/0/0)  | 19 (2/0/1)| 19 (2/0/1)    | 19 (2/0/1)  | 19 (2/0/1)           | 21 (2/0/1)   | 21 (2/0/1)      |
| {[d32,B],l}         | 20 (2/0/0)  | 20 (2/0/0)  | 21 (2/0/1)| 21 (2/0/1)    | 21 (2/0/1)  | 21 (2/0/1)           | 21 (2/0/1)   | 23 (2/0/1)      |
| {[d32,B],l,d16}     | 22 (2/0/0)  | 22 (2/0/0)  | 23 (2/0/1)| 23 (2/0/1)    | 23 (2/0/1)  | 23 (2/0/1)           | 23 (2/0/1)   | 25 (2/0/1)      |
| {[d32,B],l,d32}     | 22 (2/0/0)  | 22 (0/0/0)  | 23 (2/0/1)| 23 (2/0/1)    | 23 (2/0/1)  | 23 (2/0/1)           | 23 (2/0/1)   | 25 (2/0/1)      |

---

## Page 207

# CACHE CASE (Continued)

| Source Address Mode | Destination |        |        |        |        |            |
|---------------------|-------------|--------|--------|--------|--------|------------|
|                     | (dg,An,Xn)  | (d16,An,Xn) | (B)    | (d16,B) | (d32,B) | ([B],I)    | ([B],I,d16) | ([B],I,d32) |
| Rn                  | 7 (0/0/1)  | 9 (0/0/1) | 8 (0/0/1) | 10 (0/0/1) | 14 (0/0/1)   | 4 (0/0/1)   | 12 (1/0/1)  | 14 (1/0/1)  | 15 (1/0/1)  |
| #<data> = B,W       | 7 (0/0/1)  | 9 (0/0/1) | 8 (0/0/1) | 10 (0/0/1) | 14 (0/0/1)   | 12 (1/0/1)  | 14 (1/0/1)  | 13 (1/0/1)  | 15 (1/0/1)  |
| #<data> > L         | 9 (0/0/1)  | 10 (0/0/1) | 10 (0/0/1) | 12 (0/0/1) | 16 (0/0/1)   | 14 (1/0/1)  | 16 (1/0/1)  | 16 (1/0/1)  | 17 (1/0/1)  |
| (An)                | 9 (1/0/1)  | 11 (0/0/1) | 10 (0/0/1) | 12 (0/0/1) | 16 (0/0/1)   | 14 (1/0/1)  | 16 (1/0/1)  | 16 (2/0/1)  | 17 (2/0/1)  |
| (An)+               | 9 (1/0/1)  | 11 (1/0/1) | 10 (0/0/1) | 12 (1/0/1) | 17 (0/0/1)   | 15 (2/0/1)  | 16 (2/0/1)  | 16 (2/0/1)  | 17 (2/0/1)  |
| -(An)               | 10 (1/0/1) | 12 (1/0/1) | 11 (0/0/1) | 13 (1/0/1) | 17 (1/0/1)   | 15 (2/0/1)  | 16 (2/0/1)  | 18 (2/0/1)  | 18 (2/0/1)  |
| (d16,An) or (d16,PC)| 10 (1/0/1) | 12 (2/0/1) | 11 (0/0/1) | 13 (1/0/1) | 17 (1/0/1)   | 15 (2/0/1)  | 17 (2/0/1)  | 18 (2/0/1)  | 18 (2/0/1)  |
| [xxx].W             | 9 (1/0/1)  | 11 (1/0/1) | 10 (1/0/1) | 12 (1/0/1) | 16 (0/1/0)   | 14 (2/0/1)  | 16 (2/0/1)  | 17 (2/0/1)  | 17 (2/0/1)  |
| [xxx].L             | 9 (1/0/1)  | 11 (1/0/1) | 10 (1/0/1) | 12 (1/0/1) | 16 (0/1/0)   | 14 (2/0/1)  | 16 (2/0/1)  | 18 (2/0/1)  | 17 (2/0/1)  |
| (dg,An,Xn) or (dg,PC,Xn) | 12 (1/0/1) | 14 (1/0/1) | 13 (1/0/1) | 15 (1/0/1) | 19 (1/0/0) | 17 (2/0/1) | 19 (2/0/1) | 20 (2/0/1) | 20 (2/0/1) |
| (d16,An,Xn) or (d16,PC,Xn) | 12 (1/0/1) | 14 (1/0/1) | 13 (1/0/1) | 15 (1/0/1) | 19 (1/0/0) | 18 (2/0/1) | 19 (2/0/1) | 20 (2/0/1) | 20 (2/0/1) |
| (B)                 | 12 (1/0/1) | 14 (1/0/1) | 13 (1/0/1) | 15 (1/0/1) | 19 (1/0/1)   | 18 (2/0/1)  | 19 (2/0/1)  | 20 (2/0/1)  | 20 (2/0/1)  |
| (d16,B)             | 14 (1/0/1) | 16 (1/0/1) | 15 (1/0/1) | 17 (1/0/0) | 21 (1/0/0)   | 19 (2/0/1)  | 21 (2/0/0)  | 22 (2/0/0)  | 22 (2/0/0)  |
| (d32,B)             | 18 (1/0/1) | 20 (1/0/1) | 19 (1/0/1) | 21 (1/0/1) | 25 (1/0/1)   | 23 (2/0/1)  | 25 (2/0/1)  | 26 (2/0/1)  | 26 (2/0/1)  |
| ([B],I)             | 12 (2/0/1) | 14 (2/0/1) | 13 (2/0/0) | 15 (2/0/0) | 19 (2/0/0)   | 18 (2/0/0)  | 20 (2/0/0)  | 20 (2/0/0)  | 20 (2/0/0)  |
| ([B],I,d16)         | 19 (2/0/1) | 21 (2/0/1) | 20 (2/0/1) | 22 (2/0/1) | 26 (2/0/1)   | 24 (2/0/1)  | 26 (2/0/1)  | 27 (2/0/1)  | 27 (2/0/1)  |
| ([B],I,d32)         | 19 (2/0/1) | 21 (2/0/1) | 22 (2/0/1) | 24 (2/0/1) | 27 (2/0/1)   | 25 (2/0/1)  | 27 (2/0/1)  | 27 (2/0/1)  | 27 (2/0/1)  |
| ([d16,B],I)         | 19 (2/0/1) | 21 (2/0/1) | 22 (2/0/1) | 22 (2/0/1) | 27 (2/0/1)   | 25 (2/0/1)  | 27 (2/0/1)  | 28 (2/0/1)  | 28 (2/1/1)  |
| ([d16,B],I,d16)     | 19 (2/0/1) | 21 (2/0/1) | 22 (2/0/1) | 22 (2/0/1) | 27 (2/0/1)   | 25 (2/0/1)  | 27 (2/0/1)  | 29 (3/0/1)  | 29 (3/0/1)  |
| ([d16,B],I,d32)     | 22 (2/0/1) | 23 (2/0/1) | 22 (2/0/1) | 24 (2/0/1) | 29 (2/0/1)   | 26 (3/0/1)  | 30 (3/0/1)  | 31 (3/0/1)  | 31 (3/0/1)  |
| ([d32,B],I)         | 23 (2/0/1) | 25 (2/0/1) | 22 (2/0/1) | 24 (2/0/1) | 29 (2/0/1)   | 26 (3/0/1)  | 30 (3/0/1)  | 32 (3/0/1)  | 32 (3/0/1)  |
| ([d32,B],I,d16)     | 25 (2/0/1) | 27 (2/0/1) | 26 (2/0/1) | 28 (2/0/1) | 31 (2/0/1)   | 30 (3/0/1)  | 34 (3/0/1)  | 35 (3/0/1)  | 35 (3/0/1)  |
| ([d32,B],I,d32)     | 25 (2/0/1) | 27 (2/0/1) | 26 (2/0/1) | 28 (2/0/1) | 32 (0/1/0)   | 31 (3/0/1)  | 34 (3/0/1)  | 36 (3/0/1)  | 35 (3/0/1)  |
| [d32,B],I,d32)      | 25 (2/0/1) | 27 (2/0/1) | 26 (2/0/1) | 28 (2/0/1) | 32 (0/1/0)   | 31 (3/0/1)  | 34 (3/0/1)  | 36 (3/0/1)  | 35 (3/0/1)  |

# CACHE CASE (Concluded)

| Source Address Mode | Destination       |            |            |            |            |                |
|---------------------|-------------------|------------|------------|------------|------------|----------------|
|                     | ([d16,B],I)       | ([d16,B],I,d16) | ([d16,B],I,d32) | ([d32,B],I) | ([d32,B],I,d16) | ([d32,B],I,d32) |
| Rn                  | 14 (1/0/1)        | 16 (1/0/1) | 17 (1/0/1) | 18 (1/0/1) | 20 (1/0/1) | 21 (1/0/1)      |
| #<data> = B,W       | 14 (1/0/1)        | 16 (1/0/1) | 17 (1/0/1) | 18 (1/0/1) | 20 (1/0/1) | 21 (1/0/1)      |
| #<data> > L         | 16 (1/0/1)        | 18 (1/0/1) | 19 (1/0/1) | 20 (1/0/1) | 22 (1/0/1) | 23 (1/0/1)      |
| (An)                | 16 (2/0/1)        | 18 (2/0/1) | 19 (2/0/1) | 20 (2/0/1) | 22 (2/0/1) | 23 (2/0/1)      |
| (An)+               | 16 (2/0/1)        | 18 (2/0/1) | 19 (2/0/1) | 20 (2/0/1) | 22 (2/0/1) | 23 (2/0/1)      |
| -(An)               | 17 (2/0/1)        | 19 (2/0/1) | 20 (2/0/1) | 21 (2/0/1) | 23 (2/0/1) | 24 (2/0/1)      |
| (d16,An) or (d16,PC) | 17 (2/0/1)       | 19 (2/0/1) | 20 (2/0/1) | 21 (2/0/1) | 23 (2/0/1) | 24 (2/0/1)      |
| [xxx].W             | 16 (2/0/1)        | 18 (2/0/1) | 19 (2/0/1) | 20 (2/0/1) | 22 (2/0/1) | 23 (2/0/1)      |
| [xxx].L             | 16 (2/0/1)        | 18 (2/0/1) | 19 (2/0/1) | 20 (2/0/1) | 22 (2/0/1) | 23 (2/0/1)      |
| (dg,An,Xn) or (dg,PC,Xn) | 19 (2/0/1)   | 21 (2/0/0) | 22 (2/0/1) | 23 (2/0/1) | 25 (2/0/1) | 26 (2/0/1)      |
| (d16,An,Xn) or (d16,PC,Xn) | 19 (2/0/1) | 21 (2/0/1) | 22 (2/0/1) | 23 (2/0/1) | 25 (2/0/1) | 26 (2/0/1)      |
| (B)                 | 19 (2/0/1)        | 21 (2/0/1) | 22 (2/0/1) | 23 (2/0/1) | 25 (2/0/1) | 26 (2/0/1)      |
| (d16,B)             | 21 (2/0/1)        | 23 (2/0/1) | 24 (2/0/1) | 25 (2/0/1) | 27 (2/0/1) | 28 (2/0/1)      |
| (d32,B)             | 25 (2/0/1)        | 27 (2/0/1) | 29 (2/0/1) | 30 (2/0/1) | 32 (2/0/1) | 33 (3/0/1)      |
| ([B],I)             | 24 (2/0/1)        | 26 (2/0/1) | 29 (3/0/1) | 27 (3/0/1) | 29 (3/0/1) | 30 (3/0/1)      |
| ([B],I,d16)         | 26 (3/0/1)        | 28 (3/0/1) | 29 (3/0/1) | 30 (3/0/1) | 34 (3/0/1) | 35 (3/0/1)      |
| ([B],I,d32)         | 26 (3/0/1)        | 29 (3/0/1) | 30 (3/0/1) | 31 (3/0/1) | 32 (3/0/1) | 33 (3/0/1)      |
| ([d16,B],I)         | 28 (3/0/1)        | 31 (3/0/1) | 31 (3/0/1) | 32 (3/0/1) | 34 (3/0/1) | 35 (3/0/1)      |
| ([d16,B],I,d16)     | 28 (3/0/1)        | 31 (3/0/1) | 31 (3/0/1) | 32 (3/0/1) | 34 (3/0/1) | 35 (3/0/1)      |
| ([d16,B],I,d32)     | 30 (3/0/1)        | 32 (3/0/1) | 33 (3/0/1) | 34 (3/0/1) | 36 (3/0/1) | 37 (3/0/1)      |
| ([d32,B],I)         | 30 (3/0/1)        | 32 (3/0/1) | 33 (3/0/1) | 34 (3/0/1) | 36 (3/0/1) | 37 (3/0/1)      |
| ([d32,B],I,d16)     | 31 (3/0/1)        | 34 (3/0/1) | 34 (3/0/1) | 35 (3/0/1) | 37 (3/0/1) | 38 (3/0/1)      |
| ([d32,B],I,d32)     | 32 (3/0/1)        | 34 (3/0/1) | 35 (3/0/1) | 36 (3/0/1) | 38 (3/0/1) | 39 (3/0/1)      |

---

## Page 208

# WORST CASE

## Source Address Mode

|        | Destination                                                                                                                                                          |
|--------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------|
|        | An          | Dn          | (An)        | (An)+        | –(An)       | (d16,An)    | (xxx).W     | (xxx).L     |
| Rn     | 3 0/1/1/0   | 3 0/1/1/0   | 5 0/1/1/0   | 5 0/1/1/0    | 6 0/1/1/1   | 7 0/1/1/1   | 9 0/2/1/1   | 9 0/2/1/1   |
| #<data>_B,W | 3 0/1/0     | 3 0/1/0     | 5 0/1/0     | 5 0/1/1/0    | 6 0/1/1/1   | 7 0/1/1/1   | 9 0/1/1/1   | 9 0/2/1/1   |
| #<data>_L   | 5 0/1/1/0   | 5 0/1/1/0   | 5 0/1/1/0   | 7 0/0/1/1    | 7 0/0/1/1   | 9 0/1/1/1   | 9 0/1/1/1   | 11 0/2/1/1  |
| (An)+  | 7 1/1/0/1   | 7 1/1/0/1   | 9 1/1/1/1   | 9 1/1/1/1    | 9 1/1/1/1   | 11 1/1/1/1  | 11 1/1/2/1  | 13 1/2/1/1  |
| –(An)+ | 7 1/1/0/1   | 7 1/1/0/1   | 9 1/1/1/1   | 9 1/1/1/1    | 9 1/1/1/1   | 11 1/1/1/1  | 11 1/1/2/1  | 13 1/2/1/1  |
| –(An)  | 8 1/1/0/0   | 8 1/1/0/0   | 10 1/1/0/1  | 10 1/1/1/0   | 10 1/1/1/0  | 12 1/1/1/1  | 12 1/1/2/1  | 14 1/2/1/1  |
| (d16,An) or (d16,PC) | 9 1/2/0    | 9 1/2/0    | 11 1/2/1/1  | 11 1/2/1/1   | 11 1/2/1/1  | 13 1/2/1/1  | 13 1/2/2/1  | 15 1/3/1/1  |
| (xxx).W | 8 1/2/0     | 8 1/2/0     | 10 1/2/1    | 10 1/2/1     | 10 1/2/1    | 12 1/2/1    | 12 1/2/2/1  | 12 1/3/1/1  |
| (xxx).L | 10 1/2/0    | 10 1/2/0    | 12 1/2/1    | 12 1/2/1     | 12 1/2/1    | 14 1/2/1    | 14 1/2/2/1  | 14 1/3/1/1  |

| dg,An,Xn) or (d16,PC,Xn) | 11 1/2/0/0   | 11 2/0/0/0  | 13 1/2/1/1  | 13 1/2/1/1  | 13 1/2/1/1  | 15 1/2/1/1  | 15 1/2/2/1  | 17 1/3/1/1  |
| d16,An,Xn) or (d16,PC,Xn) | 12 1/2/0/0   | 12 2/0/0/0  | 14 1/2/1/1  | 14 1/2/1/1  | 14 1/2/1/1  | 16 1/2/1/1  | 16 1/2/2/1  | 18 1/3/1/1  |
| B      | 15 1/2/0/1   | 15 2/0/0/1   | 17 1/2/1/1  | 17 1/2/1/1  | 17 1/2/1/1  | 19 1/2/1/1  | 19 1/2/2/1  | 21 2/3/1/1  |
| (d16,B)| 15 1/2/0/0   | 15 2/0/0/1   | 17 1/2/1/1  | 17 1/2/1/1  | 17 1/2/1/1  | 19 1/2/1/1  | 19 1/2/2/1  | 21 2/3/1/1  |
| (d32,B) | 19 1/3/0    | 19 3/1/0    | 21 1/3/1    | 21 1/3/1    | 21 1/3/1    | 23 1/3/1    | 23 1/3/2/1  | 23 2/3/1/1  |
| (B).l  | 16 2/2/0    | 16 2/2/0    | 18 2/2/1   | 18 2/2/1    | 18 2/2/1   | 20 2/2/2    | 20 2/2/2    | 22 2/3/1/1  |
| ([B].l,d16) | 19 2/2/0  | 19 2/2/0  | 21 2/2/1    | 21 2/2/1  | 21 2/2/1   | 23 2/2/1    | 23 2/2/2/1  | 25 2/3/1  |
| [B].l,d32) | 20 2/3/0  | 20 2/3/0  | 22 2/3/1    | 22 2/3/1  | 22 2/3/1   | 24 2/3/2/1  | 24 2/3/2/1  | 26 2/4/1/1  |
| ([d16,B].l) | 20 2/3/0 | 20 2/3/0   | 22 2/3/1    | 22 2/3/1  | 22 2/3/1   | 24 2/3/2    | 24 2/3/2/1  | 25 2/2/1/1  |
| ([d16,B].l,d16) | 22 3/3/0 | 22 3/3/0 | 24 2/3/1    | 24 2/3/1  | 24 2/3/1   | 26 2/3/2/1  | 26 2/3/2/1  | 28 2/4/1/1  |
| ([d16,B].l,d32) | 22 3/3/0 | 22 3/3/0 | 24 2/3/1    | 24 2/3/1  | 24 2/3/1   | 26 2/3/2/1  | 26 2/3/2/1  | 28 2/6/4    |
| ([d32,B].l) | 23 2/3/0 | 23 2/3/0    | 25 2/3/1    | 25 2/3/1  | 25 2/3/1   | 27 2/3/1/1  | 27 2/3/1/1  | 29 2/4/1  |
| ([d32,B].l,d16) | 23 2/3/0 | 23 2/3/0  | 25 2/3/1    | 25 2/3/1  | 25 2/3/1   | 27 2/3/1    | 27 2/3/1/1  | 29 2/5/4    |

# WORST CASE (Continued)

## Source Address Mode

|        | Destination                                                                                                                                                              |
|--------|--------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
|        | (dg,An,Xn)     | (d16,An,Xn)    | (B)             | (d16,B)         | (d32,B)         | (B).l           | ([B].l,d16)    | ([B].l,d32)    |
| Rn     | 9 0/1/1/0      | 12 0/2/1/0     | 10 0/1/1/1      | 14 0/2/1/1      | 19 0/2/1/1      | 14 1/1/1/1      | 17 1/2/1/1     | 20 1/2/1/1     |
| #<data>_B,W | 9 0/1/1/2   | 12 0/2/2/1     | 10 0/1/1/1      | 14 0/2/1/2      | 19 0/2/1/2      | 14 1/1/1/2      | 17 1/2/1/2     | 20 1/2/1/2     |
| #<data>_L   | 11 0/1/1/1  | 14 0/2/1/1     | 10 0/2/1/1      | 15 0/2/1/1      | 21 0/2/1/1      | 16 1/1/1/1      | 19 1/2/1/1     | 22 1/2/1/1     |
| (AN)    | 11 1/1/1/1    | 14 1/2/1/1     | 13 1/1/1/1      | 16 1/2/1/1      | 21 1/2/1/1      | 16 1/1/1/1      | 19 1/2/1/1     | 22 1/2/1/1     |
| (AN)+   | 11 1/1/1/1    | 14 1/2/1/1     | 13 1/1/1/1      | 16 1/2/1/1      | 21 1/2/1/1      | 16 1/1/1/1      | 19 1/2/1/1     | 22 1/2/1/1     |
| –(AN)   | 12 1/1/1/2    | 15 2/2/1/2     | 14 1/1/1/1      | 17 1/1/1/1      | 21 1/2/1/2      | 17 1/2/1/1      | 20 2/2/1/1     | 22 2/3/1/1     |
| (d16,An) or (d16,PC) | 13 1/2/1/1  | 16 2/3/1/1     | 14 1/2/1/1      | 18 1/2/1/1      | 23 1/2/1/1      | 18 1/2/1/1      | 21 2/2/1/1     | 24 2/3/1/1     |
| (xxx).W | 14 1/1/2/1    | 17 1/2/1/1     | 15 1/1/1/1      | 19 1/2/1/1      | 22 1/3/1/1      | 13 2/1/1        | 20 2/3/1/1     | 23 2/3/1/1     |
| (xxx).L | 16 1/2/1/1    | 19 1/3/1/1     | 15 1/2/1/1      | 19 1/2/1/1      | 24 1/3/1/1      | 14 3/1/1        | 21 3/1/1       | 23 2/3/1/1     |

| (dg,An,Xn) or (d16,PC,Xn) | 15 1/2/1/2   | 18 1/3/1/1    | 16 1/2/1/0   | 20 1/3/1/1  | 25 1/3/1/1   | 16 2/2/1/1   | 23 2/3/1/1   | 26 2/3/1/1   |
| (d16,An,Xn) or (d16,PC,Xn) | 16 1/2/0/0   | 19 1/3/1/0    | 16 1/2/1/1   | 20 1/3/1/1  | 25 1/3/1/1   | 16 3/1/1     | 24 3/3/1/1   | 27 2/3/1/1   |
| (B)     | 16 1/2/1/1    | 19 1/3/1/0    | 17 1/2/1/1   | 21 1/3/1/0  | 26 1/3/1/0   | 17 2/2/1/1   | 24 2/3/1/1   | 27 2/3/1/1   |
| (d16,B) | 21 1/3/1/0    | 21 1/3/1/0    | 18 1/4/1/1   | 33 1/3/1/1  | 24 2/3/1/1   | 27 2/3/1/1   | 30 3/4/1/1   | 34 3/4/1/1   |
| (d32,B) | 20 2/2/1/1    | 20 2/2/1/1    | 18 2/3/2/1   | 34 2/4/1/1  | 31 3/2/1/0   | 28 3/3/1/1   | 31 3/4/1/1   | 36 3/4/1/1   |
| ([B].l) | 22 3/1/1/0    | 26 2/3/1/1    | 22 2/3/1/1   | 36 2/4/1/1  | 37 2/4/1/1   | 29 2/4/1/1   | 32 3/4/1/1   | 38 3/4/1/1   |
| ([B].l,d16) | 22 3/1/1/0  | 26 2/3/1/1    | 22 2/3/1/0   | 36 2/4/1/1  | 37 2/4/1/1   | 28 3/3/1/1   | 33 3/4/1/1   | 38 3/4/1/1   |
| ([B].l,d32) | 27 2/3/1/1  | 30 2/3/1/1    | 25 2/3/1/1   | 39 3/4/1/1  | 41 3/4/1/1   | 24 4/3/1/1   | 34 4/3/1/1   | 40 4/3/1/1   |
| ([d16,B].l) | 27 2/3/1/1 | 30 2/3/1/1    | 25 2/3/1/1   | 39 3/5/1/0  | 41 3/5/1/1   | 26 3/4/1/0   | 39 3/5/1/0   | 41 3/6/2/1   |
| ([d32,B].l) | 29 3/1/1/1 | 32 4/1/1/0    | 30 3/2/3/1   | 44 3/4/1/0  | 44 2/3/1/1   | 30 3/4/1/0   | 33 3/5/1/0   | 37 3/4/1/1   |
| ([d32,B].l,d16) | 31 2/4/1/1 | 34 2/5/1/1    | 32 4/1/1/0   | 36 2/5/1/0  | 41 2/5/2/1   | 32 3/4/1/1  | 39 3/5/1/1   | 42 3/5/1/0   |

---

## Page 209

# WORST CASE (Concluded)

| Source Address Mode | Destination |
|---------------------|-------------|
|                     | (1(d16,B1,I)) | (1(d16,B1,I,d16)) | (1(d16,B1,I,d32)) | (1(d32,B1,I)) | (1(d32,B1,I,d16)) | (1(d32,B1,I,d32)) |
| Rn                  | 17 (1/2/1) | 20 (1/2/1) | 23 (1/3/1) | 22 (1/2/1) | 25 (1/3/1) | 27 (1/3/1) |
| #<data>.B.W         | 17 (1/2/1) | 20 (1/2/1) | 23 (1/3/1) | 22 (1/2/1) | 25 (1/3/1) | 27 (1/3/1) |
| #<data>.L           | 19 (1/2/1) | 22 (1/2/1) | 25 (2/3/1) | 24 (1/2/1) | 27 (3/2/1) | 29 (2/3/1) |
| (An)                | 19 (2/2/1) | 22 (2/2/1) | 25 (2/3/1) | 24 (2/2/1) | 27 (3/3/1) | 29 (2/3/1) |
| An+I                | 21 (3/2/1) | 23 (2/2/1) | 25 (2/3/1) | 25 (3/1/1) | 27 (3/3/1) | 30 (2/3/1) |
| -(An)               | 20 (2/2/1) | 23 (2/2/1) | 26 (2/3/1) | 25 (2/2/1) | 28 (2/3/1) | 30 (2/3/1) |
| (d16,An) or (d16,PC) | 21 (2/2/1) | 23 (2/2/1) | 26 (2/3/1) | 25 (2/2/1) | 28 (2/3/1) | 30 (2/3/1) |
| (xxx).W             | 20 (2/3/1) | 23 (2/3/1) | 26 (2/4/1) | 29 (2/3/1) | 28 (2/4/1) | 30 (2/4/1) |
| (xxx).L             | 22 (2/3/1) | 25 (2/3/1) | 28 (2/4/1) | 29 (2/3/1) | 32 (2/4/1) | 34 (2/4/1) |
| (d8,An,Xn) or (d8,PC,Xn) | 23 (2/3/1) | 26 (2/3/1) | 29 (2/4/1) | 30 (2/3/1) | 31 (2/4/1) | 33 (2/4/1) |
| (d16,An,Xn) or (d16,PC,Xn) | 24 (2/3/1) | 27 (2/3/1) | 30 (2/4/1) | 31 (2/3/1) | 33 (2/4/1) | 34 (2/3/1) |
| bd                  | 24 (2/3/1) | 37 (2/3/1) | 30 (2/4/1) | 31 (2/3/1) | 33 (2/4/1) | 34 (2/3/1) |
| (bd,IB)             | 27 (2/3/1) | 30 (2/3/1) | 33 (2/4/1) | 31 (2/3/1) | 35 (2/4/1) | 37 (2/4/1) |
| (bd,z8)             | 31 (2/4/1) | 32 (2/3/1) | 37 (2/4/1) | 33 (3/5/1) | 35 (3/5/1) | 41 (3/5/1) |
| ([B1,I]             | 28 (3/1/1) | 31 (3/3/1) | 34 (3/4/1) | 31 (3/3/1) | 32 (3/4/1) | 38 (3/4/1) |
| (B1,d16)            | 31 (3/3/1) | 34 (3/3/1) | 37 (3/4/1) | 40 (3/4/1) | 42 (3/5/1) | 43 (3/5/1) |
| ([B1,d32)           | 32 (3/4/1) | 35 (3/4/1) | 38 (3/5/1) | 41 (3/5/1) | 42 (3/4/1) | 43 (3/5/1) |
| (d16,B1,I)          | 31 (3/4/1) | 38 (3/4/1) | 40 (3/5/1) | 42 (3/4/1) | 42 (3/4/1) | 44 (3/5/1) |
| (d16,B1,d16)        | 34 (3/4/1) | 37 (3/4/1) | 40 (3/5/1) | 41 (3/4/1) | 42 (3/4/1) | 44 (3/5/1) |
| (d16,B1,d32)        | 35 (3/4/1) | 38 (3/4/1) | 41 (3/5/1) | 42 (3/4/1) | 43 (3/5/1) | 45 (3/5/1) |
| (d32,B1,I)          | 38 (3/4/1) | 40 (3/5/1) | 43 (3/5/1) | 44 (3/5/1) | 44 (3/5/1) | 46 (3/5/1) |
| (d32,B1,d16)        | 39 (3/5/1) | 42 (3/5/1) | 45 (3/6/1) | 46 (3/5/1) | 47 (3/6/1) | 49 (3/6/1) |

---

## Page 210

# 9.2.7 Special Purpose MOVE Instruction

The special purpose MOVE timing table indicates the number of clock periods needed for the processor to fetch, calculate, and perform the special purpose MOVE operation on the control registers or specified effective address. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction | Best Case | Cache Case | Worst Case |
|-------------|-----------|------------|------------|
| EXG Ry,Rx   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| MOVEC Cr,Rn | 3 (0/0/0) | 6 (0/0/0)  | 7 (0/1/0)  |
| MOVEC Rn,Cr | 9 (0/0/0) | 12 (0/0/0) | 13 (0/1/0) |
| MOVE PSW,Rn | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| MOVE PSW,Mem| 5 (0/1/0) | 5 (0/1/1)  | 7 (0/1/1)  |
| MOVE EA,CCR | 4 (0/0/0) | 8 (0/0/0)  | 5 (0/1/0)  |
| MOVE EA,SR  | 8 (0/0/0) | 8 (0/0/0)  | 11 (0/2/0) |
| MOVE EA,Rn  | 8+4n (n/0/0) | 8+4n (n/0/0) | 9+4n (n/0/1) |
| MOVEM RL,EA | 4+3n (0/0/n) | 4+3n (0/0/n) | 5+3n (0/1/n) |
| MOVEP.W Dn,(d16,An) | 8 (0/0/2) | 11 (0/0/2) | 11 (0/1/2) |
| MOVEP.L Dn,(d16,An) | 14 (0/0/4) | 17 (0/0/4) | 17 (0/1/4) |
| MOVEP.W (d16,An),Dn | 10 (2/0/0) | 12 (2/0/0) | 12 (2/1/0) |
| MOVEP.L (d16,An),Dn | 16 (4/0/0) | 18 (4/0/0) | 18 (4/1/0) |
| \#* MOVES EA,Rn | 7 (1/0/0) | 7 (1/0/0) | 8 (1/1/0) |
| \# MOVES Rn,EA | 5 (0/0/1) | 5 (0/0/1) | 7 (0/1/1) |
| \# USP | 0 (0/0/0) | 2 (0/0/0) | 3 (0/1/0) |
| SWAP Rx,Ry | 1 (0/0/0) | 4 (0/0/0) | 4 (0/1/0) |

n = number of registers to transfer  
RL = Register List  
\# = Add Fetch Effective Address time  
\# = Add Calculate Effective Address time  
\#* = Add Calculate Immediate Address time

---

## Page 211

# 9.2.8 Arithmetic/Logical Operations

The arithmetic/logical operations timing table indicates the number of clock periods needed for the processor to perform the specified arithmetic/logical operation using the specified addressing mode. It also includes, in worst case, the amount of time needed to prefetch the instruction. Footnotes specify when to add either fetch address or fetch immediate effective address time. This sum gives the total effective execution time for the operation using the specified addressing mode. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction | Best Case | Cache Case | Worst Case |
|-------------|-----------|------------|------------|
| ADD EA,Dn   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| ADD EA,An   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| ADD Dn,EA   | 3 (0/1/1) | 4 (0/0/1)  | 6 (1/1/1)  |
| AND EA,Dn   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| AND EA,An   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| AND Dn,EA   | 3 (0/1/1) | 4 (0/0/1)  | 6 (1/1/1)  |
| EOR Dn,Dn   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| EOR Dn,Mem  | 3 (0/1/1) | 4 (0/0/1)  | 6 (1/1/1)  |
| OR EA,Dn    | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| OR EA,An    | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| OR Dn,EA    | 3 (0/1/1) | 4 (0/0/1)  | 6 (1/1/1)  |
| SUB EA,Dn   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| SUB EA,An   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| SUB Dn,EA   | 3 (0/1/1) | 4 (0/0/1)  | 6 (1/1/1)  |
| CMP EA,Dn   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| CMP EA,An   | 1 (0/0/0) | 4 (0/0/0)  | 4 (0/1/0)  |
| CMP2 EA,Rn  | 16 (1/0/0)| 18 (1/0/0) | 18 (1/1/0) |
| MUL.W EA,Dn | 25 (0/0/0)| 27 (0/0/0) | 28 (0/1/0) |
| MUL.L EA,Dn | 41 (0/0/0)| 43 (0/0/0) | 44 (0/1/0) |
| DIVU.W EA,Dn| 42 (0/0/0)| 44 (0/0/0) | 44 (0/1/0) |
| DIVU.L EA,Dn| 76 (0/0/0)| 78 (0/0/0) | 78 (0/1/0) |
| DIVS.W EA,Dn| 54 (0/0/0)| 56 (0/0/0) | 56 (0/1/0) |
| DIVS.L EA,Dn| 88 (0/0/0)| 90 (0/0/0) | 90 (0/1/0) |

* Add Fetch Effective Address time  
** Add Fetch Immediate Address time

# 9.2.9 Immediate Arithmetic/Logical Operations

The immediate arithmetic/logical operations timing table indicates the number of clock periods needed for the processor to fetch the source immediate data value, and perform the specified arithmetic/logical operation using the specified destination addressing mode. Footnotes indicate when to add appropriate fetch effective or fetch immediate effective address times. This computation will give the total execution time needed to perform the appropriate immediate arithmetic/logical operation. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

---

## Page 212

# Instruction Table

| Instruction       | Best Case | Cache Case | Worst Case  |
|-------------------|-----------|------------|-------------|
| MOVEQ #\<data\>,Dn | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |
| ADDQ #\<data\>,Dn  | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |
| ADDQ #\<data\>,Mem | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)   |
| SUBQ #\<data\>,Rn  | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |
| SUBQ #\<data\>,Mem | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)   |
| ADDI #\<data\>,Dn  | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |
| ADDI #\<data\>,Mem | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)   |
| ANDI #\<data\>,Dn  | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |
| ANDI #\<data\>,Mem | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)   |
| EORI #\<data\>,Dn  | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |
| EORI #\<data\>,Mem | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)   |
| ORI #\<data\>,Dn   | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |
| ORI #\<data\>,Mem  | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)   |
| SUBI #\<data\>,Dn  | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |
| SUBI #\<data\>,Mem | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)   |
| CMPI #\<data\>,EA  | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)   |

*Add Fetch Effective Address time  
**Add Fetch Immediate Address time  

# 9.2.10 Binary Coded Decimal Operations

The binary coded decimal operations table indicates the number of clock periods needed for the processor to perform the specified operation using the given addressing modes, with complete execution times given. No additional tables are needed to calculate total effective execution time for these instructions. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction           | Best Case  | Cache Case | Worst Case  |
|-----------------------|------------|------------|-------------|
| ABCD Dn,Dn            | 4 (0/0/0)  | 4 (0/0/0)  | 5 (0/1/0)   |
| ABCD - (An) , - (An)  | 14 (2/0/1) | 16 (2/0/1) | 17 (2/1/1)  |
| SBCD Dn,Dn            | 4 (0/0/0)  | 4 (0/0/0)  | 5 (0/1/0)   |
| SBCD - (An) , - (An)  | 14 (2/0/1) | 16 (2/0/1) | 17 (2/1/1)  |
| ADDX Dn,Dn            | 2 (0/0/0)  | 2 (0/0/0)  | 3 (0/1/0)   |
| ADDX - (An) , - (An)  | 10 (2/0/1) | 12 (2/0/1) | 13 (2/1/1)  |
| SUBX Dn,Dn            | 2 (0/0/0)  | 2 (0/0/0)  | 3 (0/1/0)   |
| SUBX - (An) , - (An)  | 10 (2/0/1) | 12 (2/0/1) | 13 (2/1/1)  |
| CMPM (An) + , (An) +  | 8 (2/0/0)  | 9 (2/0/0)  | 10 (2/1/0)  |
| PACK Dn,Dn,#\<data\>  | 3 (0/0/0)  | 6 (0/0/0)  | 7 (0/1/0)   |
| PACK - (An) , - (An),#\<data\> | 11 (1/0/1) | 13 (1/0/1) | 13 (1/1/1) |
| UNPK Dn,Dn,#\<data\>  | 5 (0/0/0)  | 8 (0/0/0)  | 9 (0/1/0)   |
| UNPK - (An) , - (An),#\<data\> | 11 (1/0/1) | 13 (1/0/1) | 13 (1/1/1) |

---

## Page 213

# 9.2.11 Single Operand Instructions

The single operand instructions table indicates the number of clock periods needed for the processor to perform the specified operation on the given addressing mode. Footnotes indicate when it is necessary to add another table entry to calculate the total effective execution time for the instruction. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction | Best Case | Cache Case | Worst Case |
|-------------|-----------|------------|------------|
| CLR Dn      | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| CLR Mem     | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)  |
| NEG Dn      | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| NEG Mem     | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)  |
| NEGX Dn     | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| NEGX Mem    | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)  |
| NOT Dn      | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| NOT Mem     | 3 (0/0/1) | 4 (0/0/1)  | 6 (0/1/1)  |
| EXT Dn      | 1 (0/0/0) | 4 (0/0/0)  | 4 (0/1/0)  |
| NBCD Dn     | 6 (0/0/0) | 6 (0/0/0)  | 6 (0/1/0)  |
| SCC Dn      | 1 (0/0/0) | 4 (0/0/0)  | 4 (0/1/0)  |
| SCC Mem     | 6 (0/0/1) | 6 (0/0/1)  | 6 (0/1/1)  |
| TAS Dn      | 1 (0/0/0) | 4 (0/0/0)  | 4 (0/1/0)  |
| TAS Mem     | 12 (1/0/1)| 12 (1/0/1) | 13 (1/1/1) |
| TST EA      | 0 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |

*Add Fetch Effective Address time  
#Add Calculate Effective Address time 

# 9.2.12 Shift/Rotate Instructions

The shift/rotate instructions table indicates the number of clock periods needed for the processor to perform the specified operation on the given addressing mode. Footnotes indicate when it is necessary to add another table entry to calculate the total effective execution time for the instruction. The number of bits shifted does not affect execution time. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

---

## Page 214

# Instruction Timing

| Instruction     | Best Case | Cache Case | Worst Case |
|-----------------|-----------|------------|------------|
| LSL Dn (Static) | 1 (0/0/0) | 4 (0/0/0)  | 4 (0/1/0)  |
| LSR Dn (Static) | 1 (0/0/0) | 4 (0/0/0)  | 4 (0/1/0)  |
| LSL Dn (Dynamic)| 3 (0/0/0) | 6 (0/0/0)  | 6 (0/1/1)  |
| LSR Dn (Dynamic)| 3 (0/0/0) | 6 (0/0/0)  | 6 (0/1/0)  |
| LSL Mem by 1    | 5 (0/0/1) | 5 (0/0/1)  | 6 (0/1/1)  |
| LSR Mem by 1    | 5 (0/0/1) | 5 (0/0/1)  | 6 (0/1/1)  |
| ASL Dn          | 5 (0/0/0) | 8 (0/0/0)  | 8 (0/1/0)  |
| ASR Dn          | 3 (0/0/0) | 6 (0/0/0)  | 6 (0/1/0)  |
| ASL Mem by 1    | 6 (0/0/1) | 6 (0/0/1)  | 7 (0/1/1)  |
| ASR Mem by 1    | 5 (0/0/1) | 5 (0/0/1)  | 6 (0/1/1)  |
| ROL Dn          | 5 (0/0/0) | 8 (0/0/0)  | 8 (0/1/0)  |
| ROR Dn          | 5 (0/0/0) | 8 (0/0/0)  | 8 (0/1/0)  |
| ROL Mem by 1    | 7 (0/0/1) | 7 (0/0/1)  | 7 (0/1/1)  |
| ROR Mem by 1    | 7 (0/0/1) | 7 (0/0/1)  | 7 (0/1/1)  |
| ROXL Dn         | 9 (0/0/0) | 12 (0/0/0) | 12 (0/1/0) |
| ROXR Dn         | 9 (0/0/0) | 12 (0/0/0) | 12 (0/1/0) |
| ROXL Mem by 1   | 5 (0/0/1) | 5 (0/0/1)  | 6 (0/1/1)  |

\* Add Fetch Effective Address time  
d Is direction of shift/rotate; L or R  

# 9.2.13 Bit Manipulation Instructions

The bit manipulation instructions table indicates the number of clock periods needed for the processor to perform the specified bit operation on the given addressing mode. Footnotes indicate when it is necessary to add another table entry to calculate the total effective execution time for the instruction. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction    | Best Case | Cache Case | Worst Case |
|----------------|-----------|------------|------------|
| BTST `<data>`,Dn | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BTST Dn,Dn     | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BTST `<data>`,Mem | 4 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BTST Dn,Mem    | 4 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BCHG `<data>`,Dn | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BCHG Dn,Dn     | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BCHG `<data>`,Mem | 4 (0/0/1) | 4 (0/0/1)  | 5 (0/1/1)  |
| BCHG Dn,Mem    | 4 (0/0/1) | 4 (0/0/1)  | 5 (0/1/1)  |
| BCLR `<data>`,Dn | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BCLR Dn,Dn     | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BCLR `<data>`,Mem | 4 (0/0/1) | 4 (0/0/1)  | 5 (0/1/1)  |
| BCLR Dn,Mem    | 4 (0/0/1) | 4 (0/0/1)  | 5 (0/1/1)  |
| BSET `<data>`,Dn | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BSET Dn,Dn     | 1 (0/0/0) | 4 (0/0/0)  | 5 (0/1/0)  |
| BSET `<data>`,Mem | 4 (0/0/1) | 4 (0/0/1)  | 5 (0/1/1)  |
| BSET Dn,Mem    | 4 (0/0/1) | 4 (0/0/1)  | 5 (0/1/1)  |

\* Add Fetch Effective Address time  
\*\* Add Fetch Immediate Address time

---

## Page 215

# 9.2.14 Bit Field Manipulation Instructions

The bit field manipulation instructions table indicates the number of clock periods needed for the processor to perform the specified bit field operation using the given addressing mode. Footnotes indicate when it is necessary to add another table entry to calculate the total effective execution time for the instruction. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction | Best Case | Cache Case | Worst Case |
|-------------|-----------|------------|------------|
| BFST         | Dn 3 (0/0/0) | 6 (0/0/0) | 7 (0/1/0) |
| * # BFST      | Mem (<5 bytes) 11 (1/0/0) | 11 (1/0/0) | 12 (1/1/0) |
| BFST         | Mem (5 bytes) 15 (2/0/0) | 15 (2/0/0) | 16 (2/1/0) |
| BFCHG        | Dn 9 (0/0/0) | 12 (0/0/0) | 12 (0/1/0) |
| BFCHG        | Mem (<5 bytes) 16 (1/0/1) | 16 (1/0/1) | 16 (1/1/1) |
| BFCHG        | Mem (5 bytes) 24 (2/0/2) | 24 (2/0/2) | 24 (2/0/2) |
| BFCLR        | Dn 9 (0/0/0) | 12 (0/0/0) | 12 (0/1/0) |
| BFCLR        | Mem (<5 bytes) 16 (1/0/1) | 16 (1/0/1) | 16 (1/1/1) |
| BFCLR        | Mem (5 bytes) 24 (2/0/2) | 24 (2/0/2) | 24 (2/0/2) |
| BFSET        | Dn 9 (0/0/0) | 12 (0/0/0) | 12 (0/1/0) |
| BFSET        | Mem (<5 bytes) 16 (1/0/1) | 16 (1/0/1) | 16 (1/1/1) |
| ** BFSET     | Mem (5 bytes) 24 (2/0/2) | 24 (2/0/2) | 24 (2/0/2) |
| BFEXT        | Dn 5 (0/0/0) | 8 (0/0/0) | 8 (0/1/0) |
| BFEXT        | Mem (<5 bytes) 13 (1/0/0) | 13 (1/0/0) | 13 (1/1/0) |
| BFEXT        | Mem (5 bytes) 18 (2/0/0) | 18 (2/0/0) | 18 (2/1/0) |
| BFEXTU       | Dn 5 (0/0/0) | 8 (0/0/0) | 8 (0/1/0) |
| BFEXTU       | Mem (<5 bytes) 13 (1/0/0) | 13 (1/0/0) | 13 (1/1/0) |
| BFEXTU       | Mem (5 bytes) 18 (2/0/0) | 18 (2/0/0) | 18 (2/1/0) |
| BFFINS       | Dn 7 (0/0/0) | 10 (0/0/0) | 10 (0/1/0) |
| BFFINS       | Mem (<5 bytes) 14 (1/0/1) | 14 (1/0/1) | 15 (1/1/1) |
| BFFINS       | Mem (5 bytes) 20 (2/0/2) | 20 (2/0/2) | 21 (2/1/2) |
| BFFFO        | Dn 15 (0/0/0) | 18 (0/0/0) | 18 (0/1/0) |
| BFFFO        | Mem (<5 bytes) 24 (1/0/0) | 24 (1/0/0) | 24 (1/1/0) |
| BFFFO        | Mem (5 bytes) 32 (2/0/0) | 32 (2/0/0) | 32 (2/1/0) |

* # Add Calculate Immediate Address time  
NOTE: A bit field of 32 bits may span 5 bytes that requires two operand cycles to access, or may span 4 bytes that requires only one operand cycle to access.

# 9.2.15 Conditional Branch Instructions

The conditional branch instructions table indicates the number of clock periods needed for the processor to perform the specified branch on the given branch size, with complete execution times given. No additional tables are needed to calculate total effective execution time for these instructions. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction | Best Case | Cache Case | Worst Case |
|-------------|-----------|------------|------------|
| Bcc (taken) | 3 (0/0/0) | 6 (0/0/0) | 9 (0/2/0) |
| Bcc.B (not taken) | 1 (0/0/0) | 4 (0/0/0) | 5 (0/1/0) |
| Bcc.W (not taken) | 3 (0/0/0) | 6 (0/0/0) | 7 (0/1/0) |
| Bcc.L (not taken) | 3 (0/0/0) | 6 (0/0/0) | 9 (0/2/0) |
| DBcc (cc= false, count not expired) | 3 (0/0/0) | 6 (0/0/0) | 9 (0/2/0) |
| DBcc (cc= false, count expired) | 7 (0/0/0) | 10 (0/0/0) | 10 (0/3/0) |
| DBcc (cc= true) | 3 (0/0/0) | 6 (0/0/0) | 7 (0/1/0) |

---

## Page 216

# 9.2.16 Control Instructions

The control instructions table indicates the number of clock periods needed for the processor to perform the specified operation. Footnotes specify when it is necessary to add an entry from another table to calculate the total effective execution time for the given instruction. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction      | Best Case | Cache Case | Worst Case |
|------------------|-----------|------------|------------|
| ANDI to SR       | 9 (0/0/0) | 12 (0/0/0) | 15 (0/2/0) |
| EORI to SR       | 9 (0/0/0) | 12 (0/0/0) | 15 (0/2/0) |
| ORI to SR        | 9 (0/0/0) | 12 (0/0/0) | 15 (0/2/0) |
| ANDI to CCR      | 9 (0/0/0) | 12 (0/0/0) | 15 (0/2/0) |
| EORI to CCR      | 9 (0/0/0) | 12 (0/0/0) | 15 (0/2/0) |
| ORI to CCR       | 9 (0/0/0) | 12 (0/0/0) | 15 (0/2/0) |
| BSR              | 5 (0/1/1) | 7 (0/1/1)  | 13 (0/2/1) |
| ** CALLM (type 0)| 28 (2/0/6)| 30 (2/0/6) | 36 (2/2/6) |
| ** CALLM (type 1) — no stack copy — | 48 (5/0/8)| 50 (5/0/8) | 56 (5/2/8) |
| ** CALLM (type 1) — no stack copy — | 55 (6/0/8)| 57 (6/0/8) | 64 (6/2/8) |
| ** CALLM (type 1) — stack copy — | 63+6n †*/# (7+n/0/8+n)| 65+6n †*/# (7+n/0/8+n) | 71+6n †*/(7+n/2/8+n) |
| * CAS (successful compare) | 15 (1/0/1) | 15 (1/0/1) | 16 (1/1/1) |
| CAS (unsuccessful compare) | 12 (1/0/0) | 12 (1/0/0) | 13 (1/1/0) |
| CAS2 (successful compare) | 23 (2/0/2) | 25 (2/0/2) | 28 (2/2/2) |
| CAS2 (unsuccessful compare) | 19 (2/0/1) | 22 (2/0/1) | 25 (2/2/1) |
| CHK              | 8 (0/0/0) | 8 (0/0/0)  | 8 (0/1/0)  |
| * CHK2 EA,Rn     | 16 (2/0/0)| 18 (2/0/0) | 18 (2/1/0) |
| % JMP            | 1 (0/0/0) | 4 (0/0/0)  | 7 (0/2/0)  |
| * JSR            | 3 (0/0/1) | 5 (0/1/1)  | 11 (0/2/1) |
| # LEA            | 2 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| LINK.W           | 3 (0/0/1) | 5 (0/0/1)  | 7 (0/1/1)  |
| LINK.L           | 4 (0/0/1) | 6 (0/0/1)  | 10 (0/2/1) |
| NOP              | 2 (0/0/0) | 2 (0/0/0)  | 3 (0/1/0)  |
| # PEA            | 3 (0/0/1) | 5 (0/0/1)  | 6 (0/1/1)  |
| RTD              | 9 (1/0/0) | 10 (1/0/0) | 12 (1/2/0) |
| RTM (type 0)     | 18 (4/0/0)| 19 (4/0/0) | 22 (4/2/0) |
| RTM (type 1)     | 31 (6/0/1)| 32 (6/0/1) | 35 (6/2/1) |
| RTR              | 13 (2/0/0)| 14 (2/0/0) | 15 (2/2/0) |
| RTS              | 9 (1/0/0) | 10 (1/0/0) | 12 (1/2/0) |
| UNLK             | 5 (1/0/0) | 6 (1/0/0)  | 7 (1/1/0)  |

Footnotes:

- n: number of operand transfers required
- *: Add Fetch Effective Address time
- #: Add Calculate Effective Address time
- %: Add Jump Effective Address time
- **: Add Fetch Immediate Address time
- #: Add Calculate Immediate Address time

---

## Page 217

# 9.2.17 Exception Related Instructions

The exception related instructions table indicates the number of clock periods needed for the processor to perform the specified exception related action. Footnotes specify when it is necessary to add the entry from another table to calculate the total effective execution time for the given instruction. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Instruction      | Best Case | Cache Case | Worst Case |
|------------------|-----------|------------|------------|
| BKPT             | 9 (1/0/0) | 10 (1/0/0) | 10 (1/0/0) |
| Interrupt (I-stack) | 26 (2/0/4) | 26 (2/0/4) | 33 (2/2/4) |
| Interrupt (M-stack) | 41 (2/0/8) | 41 (2/0/8) | 48 (2/2/8) |
| RESET Instruction | 518 (0/0/0) | 518 (0/0/0) | 519 (0/1/0) |
| STOP             | 8 (0/0/0)  | 8 (0/0/0)  | 8 (0/0/0)  |
| Trace            | 25 (1/0/5) | 25 (1/0/5) | 32 (1/2/5) |
| TRAP #n          | 20 (1/0/4) | 20 (1/0/4) | 27 (1/2/4) |
| Illegal Instruction | 20 (1/0/4) | 20 (1/0/4) | 27 (1/2/4) |
| A-Line Trap      | 20 (1/0/4) | 20 (1/0/4) | 27 (1/2/4) |
| F-Line Trap      | 20 (1/0/4) | 20 (1/0/4) | 27 (1/2/4) |
| Privilege Violation | 20 (1/0/4) | 20 (1/0/4) | 27 (1/2/4) |
| TRAPcc (trap)    | 23 (1/0/5) | 25 (1/0/5) | 32 (1/2/5) |
| TRAPcc (no trap) | 1 (0/0/0)  | 4 (0/0/0)  | 5 (1/0/0)  |
| TRAPcc.w (trap)  | 23 (1/0/5) | 25 (1/0/5) | 33 (1/3/5) |
| TRAPcc.w (no trap) | 3 (0/0/0) | 6 (0/0/0) | 7 (0/1/0) |
| TRAPcc.l (trap)  | 23 (1/0/5) | 25 (1/0/5) | 33 (1/3/5) |
| TRAPcc.l (no trap) | 5 (0/0/0) | 8 (0/0/0) | 10 (0/2/0) |
| TRAPV (trap)     | 23 (1/0/5) | 25 (1/0/5) | 32 (1/2/5) |
| TRAPV (no trap)  | 1 (0/0/0)  | 4 (0/0/0)  | 5 (1/0/0)  |

# 9.2.18 Save and Restore Operations

The save and restore operations table indicates the number of clock periods needed for the processor to perform the specified state save, or return from exception, with complete execution times and stack length given. No additional tables are needed to calculate total effective execution time for these operations. The total number of clock cycles is outside the parentheses, the number of read, prefetch, and write cycles are given inside the parentheses as (r/p/w). They are included in the total clock cycle number.

| Operation           | Best Case | Cache Case | Worst Case |
|---------------------|-----------|------------|------------|
| Bus Cycle Fault (Short) | 42 (1/0/10) | 43 (1/0/10) | 50 (1/2/10) |
| Bus Cycle Fault (Long)  | 79 (1/0/24) | 79 (1/0/24) | 86 (1/2/24) |
| RTE (Normal)         | 20 (4/0/0) | 21 (4/0/0) | 24 (4/2/0)  |
| RTE (Six-Word)       | 20 (4/0/0) | 21 (4/0/0) | 24 (4/2/0)  |
| RTE (Throwaway)*     | 15 (4/0/0) | 16 (4/0/0) | 39 (4/2/0)  |
| RTE (Coprocessor)    | 31 (7/0/0) | 32 (7/0/0) | 33 (7/1/0)  |
| RTE (Short Fault)    | 42 (10/0/0) | 43 (10/0/0) | 45 (10/2/0) |
| RTE (Long Fault)     | 91 (24/0/0) | 92 (24/0/0) | 94 (24/2/0) |

*Add the time for RTE on second stack frame.

---

## Page 218

# SECTION 10  
ELECTRICAL SPECIFICATIONS

This section contains electrical specifications and associated timing information for the MC68020.

## 10.1 MAXIMUM RATINGS

| Rating                      | Symbol | Value         | Unit |
|-----------------------------|--------|---------------|------|
| Supply Voltage              | V<sub>CC</sub>   | -0.3 to +7.0  | V    |
| Input Voltage               | V<sub>in</sub>   | -0.3 to +7.0  | V    |
| Operating Temperature Range | T<sub>A</sub>    | 0 to 70       | °C   |
| Storage Temperature Range   | T<sub>stg</sub>  | -55 to 150    | °C   |

This device contains protective circuitry against damage due to high static voltages or electrical fields; however, it is advised that normal precautions be taken to avoid application of any voltages higher than maximum-rated voltages to this high-impedance circuit. Reliability of operation is enhanced if unused inputs are tied to an appropriate logic voltage level (e.g., either GND or V<sub>CC</sub>).

## 10.2 THERMAL CHARACTERISTICS - PGA PACKAGE

| Characteristic                     | Symbol | Value     | Rating   |
|------------------------------------|--------|-----------|----------|
| Thermal Resistance – Ceramic       | θ<sub>JA</sub>    | 30        | °C/W     |
| Junction to Ambient                | θ<sub>JC</sub>    | 35 ≤ x ≤ 40 | °C/W     |
| Junction to Case                   |        |           |          |

## 10.3 POWER CONSIDERATIONS

The average chip-junction temperature, T<sub>J</sub>, in °C can be obtained from:

T<sub>J</sub> = T<sub>A</sub> + (P<sub>D</sub>•θ<sub>JA</sub>)  
Where:  
T<sub>A</sub> = Ambient Temperature, °C  
θ<sub>JA</sub> = Package Thermal Resistance, Junction-to-Ambient, °C/W  
P<sub>D</sub> = P<sub>INT</sub> + P<sub>I/O</sub>  
P<sub>INT</sub> = I<sub>CC</sub> × V<sub>CC</sub>, Watts — Chip Internal Power  
P<sub>I/O</sub> = Power Dissipation on Input and Output Pins — User Determined  

For most applications P<sub>I/O</sub> < P<sub>INT</sub> and can be neglected.  

An approximate relationship between P<sub>D</sub> and T<sub>J</sub> (if P<sub>I/O</sub> is neglected) is:

P<sub>D</sub> = K ÷ (T<sub>J</sub> + 273°C)  
Solving equations 1 and 2 for K gives:  

K = T<sub>D</sub>•(T<sub>A</sub> + 273°C) + θ<sub>JA</sub>•P<sub>D</sub>²  

Where K is a constant pertaining to the particular part. K can be determined from equation 3 by measuring P<sub>D</sub> (at equilibrium) for a known T<sub>A</sub>. Using this value of K the values of P<sub>D</sub> and T<sub>J</sub> can be obtained by solving equations (1) and (2) iteratively for any value of T<sub>A</sub>.

---

## Page 219

# 10.4 DC Electrical Characteristics

(V<sub>CC</sub> = 5.0 Vdc ± 5%; V<sub>SS</sub> = 0 Vdc, T<sub>A</sub> = 0 to 70°C; see Figures 10-1, 10-2, and 10-3)

| Characteristic              | Symbol | Min | Max | Unit  |
|-----------------------------|--------|-----|-----|-------|
| Input High Voltage          | V<sub>IH</sub> | 2.0 | V<sub>CC</sub> | V     |
| Input Low Voltage           | V<sub>IL</sub> | -0.3 | 0.8 | V     |
| Input Leakage Current       |         |     |     |       |
| V<sub>SS</sub> ≤ V<sub>in</sub> ≤ V<sub>CC</sub> | I<sub>in</sub> | -2.5 | 2.5 | μA   |
|                             |         | -20 | 20  | μA   |
| Hi-Z (Off-State) Leakage    |         |     |     |       |
| Current @ 2.4 V/0.5 V       | I<sub>TSI</sub> | -20 | 20  | μA   |
| Output High Voltage         | V<sub>OH</sub> | 2.4 |     | V     |
| Output Low Voltage          |         |     |     |     |
| I<sub>OL</sub> = 3.2 mA     |          |     | 0.5 | V     |
| I<sub>OL</sub> = 5.3 mA     |          |     | 0.5 | V     |
| I<sub>OL</sub> = 2.0 mA     |          |     | 0.5 | V     |
| I<sub>OL</sub> = 10.7 mA    |          |     | 0.5 | V     |
| Power Dissipation           | P<sub>D</sub> |     | 2.0 | W     |
| Capacitance (see Note 1)    | C<sub>in</sub> |     | 20.0 | pF   |

**Note:**

1. Capacitance is periodically sampled rather than 100% tested.

---

**Figure 10-1. RESET Test Load**

![RESET Test Load Schematic](attachment:image.png)

**Figure 10-2. HALT Test Load**

![HALT Test Load Schematic](attachment:image.png)

---

## Page 220

# Preliminary

![Test Loads Diagram](Test Loads Diagram)

CL = 50 pF for ECS and OCS  
CL = 130 pF for All Other (Includes all Parasitics)  
RL = 6.0 kΩ  

R = 1.22 kΩ for A0-A31, D0-D31, BG, FC0-FC2, SIZ0-SIZ1  
R = 2 kΩ for ECS, OCS  
R = 740 Ω for AS, DS, R/W, RMC, DBEN, IPEND  

Figure 10-3. Test Loads

## 10.5 Preliminary AC Electrical Specifications - Clock Input

(See Figure 10-4)

| Num | Characteristic       | Symbol  | MC68020R12 | MC68020R16 | Unit |
|-----|----------------------|---------|------------|------------|------|
|     |                      |         | Min    Max | Min    Max |      |
| 1   | Frequency of Operation | f       | 8      12.5 | 8      16.7 | MHz  |
| 1   | Cycle Time           | tcyc    | 80     125  | 60     125  | ns   |
| 2, 3 | Clock Pulse Width   | tCL, tCH| 35     125   | 25     95   | ns   |
| 4, 5 | Rise and Fall Times | tCr, tCf| -      5     | -      5    | ns   |

![Clock Input Timing Diagram](Clock Input Timing Diagram)

Figure 10-4. Clock Input Timing Diagram

10-3_PRELIMINARY

---

## Page 221

# Preliminary

## 10.6 AC Electrical Specifications - Read and Write Cycles

(VCC = 5.0 Vdc ± 5%; VSS = 0 Vdc; TA = 0 to 70°C; see Figures 10-5, 10-6, and 10-7)

| Num | Characteristic | Symbol | Min | Max | Min | Max | Unit |
|-----|---------------|--------|-----|-----|-----|-----|------|
|     |               |        | \| | MC68020R12 | MC68020R16 | \| |
| 6   | Clock High to Address/FC/Size Valid | tCHAV | 0 | 40 | 0 | 30 | ns |
| 6A  | Clock High to ECS, OCS, HALT, RESET Asserted | tCHEV | 0 | 30 | 0 | 20 | ns |
| 7   | Clock High to Address, Data, FC, Size High Impedance | tCHAX | 0 | 80 | 0 | 60 | ns |
| 8   | Clock High to Address/FC/Size Invalid | tCHAZn | 0 | 0 | 0 | 0 | ns |
| 9   | Clock Low to AS, DS Asserted | tCLSA | 0 | 40 | 0 | 30 | ns |
| 9A¹ | AS to DS Assertion (Read) (\(Skew\)) | tTSMA | -20 | 20 | -15 | 15 | ns |
| 10  | ECS Width Asserted | tECSA | 25 | — | 20 | — | ns |
| 10A | OCS Width Asserted | tOCSA | 25 | — | 20 | — | ns |
| 11² | Address/FC/Size Valid to AS and DS Asserted (Read) | tAVSAA | 20 | — | 15 | — | ns |
| 12  | Clock Low to AS, DS Negated | tCLSN | 0 | 40 | 0 | 30 | ns |
| 12A | Clock Low to ECS/OCS Negated | tCLEN | 0 | 40 | 0 | 30 | ns |
| 13  | AS, DS Negated to Address, FC, Size Invalid | tSNAN | 20 | — | 15 | — | ns |
| 14  | AS and DS Read Width Asserted | tSWA | 120 | — | 100 | — | ns |
| 14A | DS Width Asserted Write | tSSWA | 50 | — | 40 | — | ns |
| 15  | AS, DS Width Negated | tSN | 50 | — | 40 | — | ns |
| 16² | Clock High to AS, DS, R/W, DBEN High Impedance | tCSZ | 80 | — | 60 | — | ns |
| 17⁶ | AS, DS Negated to R/W High | tSNRN | 20 | — | 15 | — | ns |
| 18  | Clock High to R/W High | tCHRH | 0 | 40 | 0 | 30 | ns |
|     | Clock Low to R/W Low | tCHRL | 0 | 40 | 0 | 30 | ns |
| 21⁶ | R/W High to AS Asserted | tRAAA | 20 | — | 15 | — | ns |
| 22⁶ | R/W High to DS Asserted (Write) | tRAASA | 90 | — | 70 | — | ns |
| 23  | Clock High to Data Out Valid | tCHQD | 0 | 40 | 0 | 30 | ns |
| 25⁶ | DS Negated to Data Out Invalid | tSNDI | 20 | — | 15 | — | ns |
| 26⁶ | Data Out Valid to DS Asserted (Write) | tDVSA | 20 | — | 15 | — | ns |
| 27  | Data-in Valid to Clock Low (Data Setup) | tDICL | 10 | — | 5 | — | ns |
| 27A | Late BERR/HALT Asserted to Clock Low Setup Time | tBELCL | 25 | — | 20 | — | ns |
| 28  | AS, DS Negated to DSACKX Negated | tSNDXN | 0 | 80 | 0 | 60 | ns |
| 29  | DS Negated to Data-In Invalid (Data-In Hold Time) | tSNDI | 0 | 0 | 0 | 0 | ns |
| 29A | DS Negated to Data-In (High Impedance) | tSNDI | 0 | 60 | 0 | 50 | ns |
| 31² | DSACKX Asserted to Data-In Valid | tDADI | — | 60 | — | 50 | ns |
| 31A³ | DSACKX Asserted to DSACKX Valid (ISACK Asserted Skew) | tDAVD | — | 40 | — | 15 | ns |
| 32  | HALT, RESET Input Transition Time | tHRI | — | 200 | — | 200 | ns |
| 33  | Clock Low to BG Asserted | tCLBA | 0 | 40 | 0 | 30 | ns |
| 34  | Clock Low to BG Negated | tCLBN | 0 | 40 | 0 | 30 | ns |
| 35  | BR Asserted to BG Asserted (RMC Not Asserted) | tBRLAGA | 1.5 | 3.5 | 1.5 | 3.5 | Clk Per |
| 37  | BGACK Asserted to BG Negated | tGAGN | 1.5 | 3.5 | 1.5 | 3.5 | Clk Per |
| 39  | BG Width Negated | tGN | 160 | — | 150 | — | ns |
| 39A | BG Width Asserted | tGA | 160 | — | 150 | — | ns |
| 40  | Clock High to DBEN Asserted (Read) | tCHDAR | 0 | 40 | 0 | 30 | ns |
| 41  | Clock Low to DBEN Negated (Read) | tCLDNR | 0 | 40 | 0 | 30 | ns |
| 42  | Clock Low to DBEN Asserted (Write) | tCLDAW | 0 | 40 | 0 | 30 | ns |
| 43  | Clock High to DBEN Negated (Write) | tCHDNW | 0 | 40 | 0 | 30 | ns |
| 44⁶ | R/W High to DBEN Asserted | tRADA | 20 | — | 15 | — | ns |
| 45⁶ | DBEN Width Asserted | Read | tDA | 80 | — | 60 | — | ns |
|     |                      | Write | tDW | 160 | — | 120 | — | ns |
| 46  | R/W Width Asserted (Write or Read) | tRWA | 180 | — | 150 | — | ns |
| 47² | Asynchronous Input Setup Time | tAIST | 10 | — | 5 | — | ns |
| 47³ | Asynchronous Input Hold Time | tAIHT | 20 | — | 15 | — | ns |
| 48⁶ | DSACKX Asserted to BERR Asserted | tDABA | — | 25 | — | 30 | ns |
| 53  | Data Out Hold from Clock High | tDOCH | 0 | — | 0 | — | ns |
| 55⁶ | R/W Asserted to Data Bus Impedance Change | tRADC | 40 | — | 40 | — | ns |
| 56  | RESET Pulse Width (Reset Instruction) | tHRPW | 512 | — | 512 | — | Clks |

---

## Page 222

# PRELIMINARY

## 10.6 AC ELECTRICAL SPECIFICATIONS - READ AND WRITE CYCLES (Continued)

### NOTES:
1. This number can be reduced to 5 nanoseconds if strobes have equal loads.
2. If the asynchronous setup time (#47) requirements are satisfied, the DSACKx low to data setup time (#31) and DSACKx low to BERR low setup time (#48) can be ignored. The data must only satisfy the data-in to clock low setup time (#27) for the following clock cycle, BERR must only satisfy the late BERR low to clock low setup time (#27A) for the following clock cycle.
3. This parameter specifies the maximum allowable skew between DSACK0 to DSACK1 asserted or DSACK1 to DSACK0 asserted, specification #47 must be met by DSACK0 or DSACK1.
4. In the absence of DSACKx, BERR is an asynchronous input using the asynchronous input setup time (#47).
5. DBEN may stay asserted on consecutive write cycles.
6. Actual value depends on the clock input waveform.

![Timing Diagrams](Image-Link)

Timing Diagrams (Figures 10-5 and 10-6) are located on a foldout page at the end of this document.

### Diagram

| Signal            | Waveform Section Numbers                        |
|-------------------|--------------------------------------------------|
| CLK               | S0, S1, S2, S3, S4, S5                          |
| A0-A31            |                                                  |
| D0-D31            |                                                  |
| FC0-FC2           |                                                  |
| SIZ0-SIZ2         |                                                  |
| ECS               |                                                  |
| OCS               |                                                  |
| AS                |                                                  |
| DS                |                                                  |
| R/W               | (44, 45)                                         |
| DBEN              | (16)                                             |
| DSACK0            |                                                  |
| DSACK1            | (33)                                             |
| BR                | (35)                                             |
| BG                |                                                  |
| BGACK             | (39, 37, 39a)                                    |

**NOTE:** Timing measurements are referenced to and from a low voltage of 0.8 volts and a high voltage of 2.0 volts, unless otherwise noted. The voltage swing through this range should start outside and pass through the range such that the rise or fall will be linear between 0.8 volts and 2.0 volts.

### Figure 10.7. Bus Arbitration Timing Diagram

#### 10-5

**PRELIMINARY**

---

## Page 223

# 10.7 AC ELECTRICAL CHARACTERISTICS - TYPICAL CAPACITANCE DERATING CURVES

Figures 10-8 through 10-13 provide the capacitance derating curves for the MC68020. These graphs may not be linear outside of range shown. Capacitance includes stray capacitance.

![Graph 1](image)

**Figure 10-8. Address Capacitance Derating Curve**

![Graph 2](image)

**Figure 10-9. DS, AS, IPEND, and BG Capacitance Derating Curve**

|      |    |  |    |
|------|----|--|----|
| _t_  |    |ns|    |
| 0    | 5  | 0 | 5  |
| 10   | 10 |  20 | 20 |
| 15   | 15 |  40 | 40 |
| 20   | 20 |  60 | 60 |
| 25   | 25 |  80 | 80 |
| 30   | 30 | 100 | 100 |
| 35   | 35 | 120 | 120 |
| 40   | 40 | 140 | 140 |
| 45   | 45 | 160 | 160 |
|      |    |180|    |
|      |    |200|    |
|      |    |220|    |
|      |    |240|    |
|      |    |260|    |
| _C$_{in}$|(pF)| |(pF)|

---

## Page 224

# Figure 10-10. DBEN Capacitance Derating Curve

![DBEN Capacitance Derating Curve](image1.png)

|  |  |  
|---|---|  
| \(t_{\text{CLDIR, CHDIW 30 ns}}\) |  |  
| \(t_{\text{CHDA, CLDIW 30 ns}}\) |  |

# Figure 10-11. ECS and OCS Capacitance Derating Curve

![ECS and OCS Capacitance Derating Curve](image2.png)

|  |  |  
|---|---|  
| \(t_{\text{CHEV 20 ns}}\) | \(t_{\text{CLEH 30 ns}}\) |

10-7

---

## Page 225

# Figures

## Figure 10-12. R/W, FC, SIZO-SIZ1, and RMC Capacitance Derating Curve

| \(C_{in}\) (pF) | t (ns) |
|-----------------|--------|
| 0               | 5      |
| 20              | 10     |
| 40              | 15     |
| 60              | 20     |
| 80              | 25     |
| 100             | 30     |
| 120             | 35     |
| 140             | 40     |
| 160             | 45     |
| 180 to 260      |        |

*t_{CHRL} 30 ns*

*t_{CHRH} 30 ns*

---

## Figure 10-13. Data Capacitance Derating Curve

| \(C_{in}\) (pF) | t (ns) |
|-----------------|--------|
| 0               | 5      |
| 20              | 10     |
| 40              | 15     |
| 60              | 20     |
| 80              | 25     |
| 100             | 30     |
| 120             | 35     |
| 140             | 40     |
| 160             | 45     |
| 180 to 260      |        |

*t_{CHDH} 30 ns*

*t_{CHDL} 30 ns*

---

10-8

---

## Page 226

# SECTION 11  
ORDERING INFORMATION AND MECHANICAL DATA

This section contains the pin assignments and package dimensions of the MC68020. In addition, detailed information is provided to be used as a guide when ordering.

## 11.1 STANDARD MC68020 ORDERING INFORMATION

| Package Type    | Frequency (MHz) | Temperature  | Order Number  |
|-----------------|-----------------|--------------|---------------|
| Pin Grid Array  | 12.5            | 0°C to 70°C  | MC68020R12    |
| RC Suffix       | 16.7            | 0°C to 70°C  | MC68020R16    |

---

## Page 227

# 11.2 Package Dimensions and Pin Assignment

**MC68020**  
RC Suffix Package  
Preliminary Mechanical Detail  

| DIM | INCHES MIN | INCHES MAX | 
|-----|------------|------------| 
| A   | 34.18      | 34.90      | 1.345 | 1.375 |
| B   | 34.18      | 34.90      | 1.345 | 1.375 |
| C   | 2.67       | 3.17       | .100  | .150  |
| D0  | .46        | .51        | .017  | .019  |
| G   | 2.54 BSC   |            | .100 BSC    |       |
| K   | 4.32       | 4.82       | .170  | .190  |
| V   | 1.74       | 2.28       | .065  | .095  |

---

## Page 228

# Pin Configuration

| Pin Number | Function |
|------------|----------|
| A1         | BGACK    |
| A2         | A1       |
| A3         | A31      |
| A4         | A28      |
| A5         | A26      |
| A6         | A23      |
| A7         | A22      |
| A8         | A19      |
| A9         | VCC      |
| A10        | GND      |
| A11        | A14      |
| A12        | A11      |
| A13        | A8       |
| B1         | N.C.     |
| B2         | BG       |
| B3         | BR       |
| B4         | A30      |
| B5         | A27      |
| B6         | A24      |
| B7         | A20      |
| B8         | A18      |
| B9         | GND      |
| B10        | A15      |
| B11        | A13      |
| B12        | A10      |
| B13        | A6       |
| C1         | RESET    |
| C2         | CLOCK    |
| C3         | N.C.     |
| C4         | A0       |
| C5         | A29      |
| C6         | A25      |
| C7         | A21      |
| C8         | A17      |
| C9         | A16      |
| C10        | A12      |
| C11        | A9       |
| C12        | A7       |
| C13        | A5       |

| Pin Number | Function |
|------------|----------|
| D1         | VCC      |
| D2         | VCC      |
| D3         | N.C.     |
| D4-D11     | –        |
| D12        | A4       |
| D13        | A3       |
| E1         | F00      |
| E2         | RMC      |
| E3         | VCC      |
| E4-E11     | –        |
| E12        | A2       |
| E13        | OCS      |
| F1         | SI20     |
| F2         | FC2      |
| F3         | FC1      |
| F4-F11     | –        |
| F12        | N.C.     |
| F13        | IPEND    |
| G1         | ECS      |
| G2         | SI21     |
| G3         | DBEN     |
| G4-G10     | –        |
| G11        | VCC      |
| G12        | GND      |
| G13        | VCC      |

| Pin Number | Function |
|------------|----------|
| H1         | CDIS     |
| H2         | AVEC     |
| H3         | DSACK0   |
| H4-H11     | –        |
| H12        | IPL2     |
| H13        | GND      |
| J1         | DSACK1   |
| J2         | BERR     |
| J3         | GND      |
| J4-J11     | –        |
| J12        | IPLO     |
| J13        | IPL1     |
| K1         | GND      |
| K2         | HALT     |
| K3         | N.C.     |
| K4-K11     | –        |
| K12        | D1       |
| K13        | D0       |
| L1         | AS       |
| L2         | R/W      |
| L3         | D30      |
| L4         | D27      |
| L5         | D23      |
| L6         | D19      |
| L7         | GND      |
| L8         | D15      |
| L9         | D11      |
| L10        | D7       |
| L11        | N.C.     |
| L12        | D3       |
| L13        | D2       |
| M1         | D5       |
| M2         | D29      |
| M3         | D26      |
| M4         | D24      |
| M5         | D21      |
| M6         | D18      |
| M7         | D16      |
| M8         | VCC      |
| M9         | D/3      |
| M10        | D10      |
| M11        | D6       |
| M12        | D5       |
| M13        | D4       |
| N1         | D31      |
| N2         | D28      |
| N3         | D25      |
| N4         | D22      |
| N5         | D20      |
| N6         | D17      |
| N7         | GND      |
| N8         | VCC      |
| N9         | D14      |
| N10        | D12      |
| N11        | D9       |
| N12        | D8       |
| N13        | N.C.     |

The VCC and GND pins are separated into three groups to provide individual power supply connections for the address bus buffers, data bus buffers, and all other output buffers and internal logic.

| Group       | VCC       | GND           |
|-------------|-----------|---------------|
| Address Bus | A9        | A10, B9       |
| Data Bus    | M8, N8    | L7, N7        |
| Logic       | D1, D2, E3, G11, G13 | G12, H13, J3, K1 |

---

## Page 229

I'm sorry, I cannot process the image as it appears to be blank. Please provide a clear and legible image of the text you want to convert, and I'll be happy to assist.

---

## Page 230

# APPENDIX A  
CONDITION CODES COMPUTATION

## A.1 INTRODUCTION

This appendix provides a discussion of how the condition codes were developed, the meanings of each bit, how they are computed, and how they are represented in the instruction set details.

Two criteria were used in developing the condition codes:  
- Consistency — across instruction, uses, and instances  
- Meaningful Results — no change unless it provides useful information  

The consistency across instructions means that instructions which are special cases of more general instructions affect the condition codes in the same way. Consistency across instances means that if an instruction ever affects a condition code, it will always affect that condition code. Consistency across uses means that whether the condition codes were set by a compare, test, or move instruction, the conditional instructions test the same situation. The tests used for the conditional instructions and the code computations are given in paragraph A.5.

## A.2 CONDITION CODE REGISTER

The condition code register portion of the status register contains five bits:  
N — Negative  
Z — Zero  
V — Overflow  
C — Carry  
X — Extend  

The first four bits are true condition code bits in that they reflect the condition of the result of a processor operation. The X bit is an operand for multiprecision computations. The carry bit (C) and the multiprecision operand extend bit (X) are separate in the M68000 Family to simplify the programming model.

## A.3 CONDITION CODE REGISTER NOTATION

In the instruction set details given in APPENDIX B, the description of the effect on the condition codes is given in the following form:

| Condition Codes: | X | N | Z | V | C |
|------------------|---|---|---|---|---|
|                  |   |   |   |   |   |

---

## Page 231

# Condition Codes

where:

| Code | Description |
|------|-------------|
| N (negative) | Set if the most significant bit of the result is set. Cleared otherwise. |
| Z (zero) | Set if the result equals zero. Cleared otherwise. |
| V (overflow) | Set if there was an arithmetic overflow. This implies that the result is not representable in the operand size. Cleared otherwise. |
| C (carry) | Set if a carry is generated out of the most significant bit of the operands for an addition. Also, set if a borrow is generated in a subtraction. Cleared otherwise. |
| X (extend) | Transparent to data movement. When affected by arithmetic operations, it is set the same as the C bit. |

The convention for the notation that is used in the condition code register representation is:

- * : set according to the result of the operation
- - : not affected by the operation
- 0 : cleared
- 1 : set
- U : undefined after the operation

## A.4 Condition Code Computation

Most operations take a source operand and a destination operand, compute, and store the result in the destination location. Unary operations take a destination operand, compute, and store the result in the destination location. Table A-1 details how each instruction sets the condition codes.

## A.5 Condition Tests

Table A-2 lists the condition names, encodings, and tests for the condition branch and set instructions. The test associated with each condition is a logical formula based on the current state of the condition codes. If this formula evaluates to one, the condition succeeds, or is true. If the formula evaluates to zero, the condition is unsuccessful, or false. For example, the T condition always succeeds, while the EQ condition succeeds only if the Z bit is currently set in the condition codes.

---

## Page 232

# Table A-1. Condition Code Computations

| Operations         | X | N | Z | V | C | Special Definition |
|--------------------|---|---|---|---|---|---------------------|
| ABCD               | * | U | ? | U | ? | C = Decimal Carry<br>Z = Z ∧ Rm . . . ∧ R0 |
| ADD, ADDI, ADDQ    | * | ? | ? | ? | ? | V = Sm ∧ Dm ∧ Rm ∧ Sm ∧ Dm ∧ Rm<br>C = Sm ∧ Dm ∨ Rm ∧ Dm ∨ Sm ∧ Rm |
| ADDX               | * | ? | ? | ? | ? | V = Sm ∧ Dm ∧ Rm ∨ Svm ∧ A Rm<br>C = Sm ∧ Dm ∨ Rm ∧ Dm ∨ Sm ∧ Rm<br>Z = Z ∧ Rm ∧ . . . ∧ R0 |
| AND, ANDI, EOR, EORI, MOVEQ, MOVE, OR, ORI, CLR, EXT, NOT, TAS, TST | - | - | * | 0 | 0 | |
| CHK                | - | - | U | U | U | Z = (R = LB) ∨ (R = UB)<br>C = (LB < U B) ∧ (R < LB) ∨ (R > UB) ∨ (UB < LB) ∧ R > U B) ∧ (R < LB) |
| CHK2, CMP2         | U | ? | U | U | ? | |
| SUB, SUBI, SUBQ    | * | ? | ? | ? | ? | V = Sm ∧ Dm ∧ Rm ∨ Sm ∧ Dm ∧ Rm<br>C = Sm ∧ Dm ∨ Rm ∧ Dm ∨ Sm ∧ Rm |
| SUBX               | * | ? | ? | ? | ? | V = Sm ∧ Dm ∧ Rm ∨ Svm ∧ A Rm<br>C = Sm ∧ Dm ∨ Rm ∧ Dm ∨ Sm ∧ Rm<br>Z = Z ∧ Rm ∧ . . . ∧ R0 |
| CAS, CAS2, CMP, CMPI, CMPM | * | ? | ? | ? | ? | V = Sm ∧ Dm ∧ Rm ∨ Sm ∧ Dm ∧ Rm<br>C = Sm ∧ Dm ∨ Rm ∧ Dm ∨ Sm ∧ Rm |
| DIVS, DIVU         | * | * | 2 | 0 | ? | V = Division Overflow |
| MULS, MULU         | * | - | 2 | 0 | ? | V = Multiplication Overflow |
| SBCD, NBCD         | * | U | ? | U | ? | C = Decimal Borrow<br>Z = Z ∧ Rm ∧ . . . ∧ R0 |
| NEG                | * | ? | ? | ? | ? | V = Dm ∧ Rm, C = Dm ∨ Rm |
| NEGX               | * | ? | ? | ? | ? | V = Dm ∧ Rm, C = Dm ∨ Rm<br>Z = Z ∧ Rm ∧ . . . ∧ R0 |
| BTST, BCHG, BSET, BCLR | - | - | - | - | - | Z = Drn |
| BFTST, BFCHG, BFSET, BFCLR, BFEXTS, BFEXTU, BFINS | - | ? | ? | 0 | 0 | N = Dm<br>Z = Dm ∧ Dm ∧ 1 A . . . A D0 |
| BFINS              | - | ? | ? | 0 | 0 | N = Sm<br>Z = Sm ∧ Smo1 A . . . A S0 |
| ASL                | * | * | ? | * | ? | V = Dm ∧ (Dm - 1 V . . . V Dm - r) V (Dm ∧ (Dm - 1 V . . . V Dm - r)<br>C = Dm ∧ rV1 |
| ASL (r = 0)        | - | * | 0 | 0 | 0 | |
| LSL, ROXL          | * | * | 0 | 2 | 0 | C = Dm ∧ rV1 |
| LSR (r = 0)        | - | * | 0 | 0 | 0 | |
| ROXL (r = 0)       | - | * | 0 | 2 | C = X |
| ROL                | - | * | 0 | 2 | C = Dm ∧ rV1 |
| ROL (r = 0)        | - | * | 0 | 0 | 0 | |
| ASR, LSR, ROXR     | * | * | 0 | 2 | C = Dr - 1 |
| ASR, LSR (r = 0)   | - | * | 0 | 0 | 0 | |
| ROXR (r = 0)       | - | * | 0 | 2 | C = X |
| ROR                | - | * | 0 | 2 | C = Dr - 1 |
| ROR (r = 0)        | - | * | 0 | 0 | 0 | |

| Symbol | Definition |
|--------|------------|
| -      | Not Affected |
| U      | Undefined, result meaningless |
| ?      | Other — See Special Definition |
| *      | General Case<br>X = C |
| Sm     | Source Operand — most significant bit |
| Dm     | Destination Operand — most significant bit |
| Rm     | Result Operand — most significant bit |
| R      | Register Tested |
| n      | Bit Number |
| r      | Shift Count |
| LB     | Lower Bound |
| UB     | Upper Bound |
| ∧      | Boolean AND |
| ∨      | Boolean OR |
| Rm     | NOT Rm |

---

## Page 233

# Table A-2. Conditional Tests

| Mnemonic | Condition     | Encoding | Test                 |
|----------|---------------|----------|----------------------|
| T*       | True          | 0000     | 1                    |
| F*       | False         | 0001     | 0                    |
| HI       | High          | 0010     | C+Z                  |
| LS       | Low or Same   | 0011     | C+Z                  |
| CC(HS)   | Carry Clear   | 0100     | C                    |
| CS(LO)   | Carry Set     | 0101     | C                    |
| NE       | Not Equal     | 0110     | Z                    |
| EQ       | Equal         | 0111     | Z                    |
| VC       | Overflow Clear| 1000     | V                    |
| VS       | Overflow Set  | 1001     | V                    |
| PL       | Plus          | 1010     | N                    |
| MI       | Minus         | 1011     | N                    |
| GE       | Greater or Equal | 1100  | N • V + N • V        |
| LT       | Less Than     | 1101     | N • V + N • V        |
| GT       | Greater Than  | 1110     | N • V • Z + N • V • Z|
| LE       | Less or Equal | 1111     | Z + N • V + N • V    |

- * = Boolean AND  
- + = Boolean OR  
- N = Boolean NOT N  

*Not available for the Bcc and cpBcc instructions*

---

## Page 234

# Appendix B: Instruction Set Details

## B.1 Introduction

This appendix contains detailed information about each instruction in the MC68020 instruction set. They are arranged in alphabetical order with the mnemonic heading set in large bold type for easy reference.

## B.2 Addressing Categories

Effective address modes may be categorized by the ways in which they may be used. The following classifications will be used in the instruction definitions.

| Category  | Description |
|-----------|-------------|
| Data      | If an effective address mode may be used to refer to data operands, it is considered a data addressing effective address mode. |
| Memory    | If an effective address mode may be used to refer to memory operands, it is considered a memory addressing effective address mode. |
| Alterable | If an effective address mode may be used to refer to alterable (writeable) operands, it is considered an alterable addressing effective address mode. |
| Control   | If an effective address mode may be used to refer to memory operands without an associated size, it is considered a control addressing effective address mode. |

Table B-1 shows the various categories to which each of the effective address modes belong.

---

## Page 235

# Table B-1. Effective Addressing Mode Categories

| Address Modes                                   | Mode | Register | Data | Memory | Control | Alterable | Assembler Syntax     |
|-------------------------------------------------|------|----------|------|--------|---------|-----------|----------------------|
| Data Register Direct                            | 000  | reg. no. | X    | —      | —       | X         | Dn                   |
| Address Register Direct                         | 001  | reg. no. | —    | —      | —       | X         | An                   |
| Address Register Indirect                       | 010  | reg. no. | X    | X      | X       | X         | (An)                 |
| Address Register Indirect with Postincrement    | 011  | reg. no. | X    | X      | —       | —         | (An) +               |
| Address Register Indirect with Predecrement     | 100  | reg. no. | X    | X      | —       | X         | - (An)               |
| Address Register Indirect with Displacement     | 101  | reg. no. | X    | X      | X       | X         | (d16, An)            |
| Address Register Indirect with Index (8-Bit Displacement) | 110 | reg. no. | X | X | X | X   | (d8, An, Xn)          |
| Address Register Indirect with Index (Base Displacement) | 110 | reg. no. | X | X | X | X   | ([bd, An], Xn)        |
| Memory Indirect Post-Indexed                    | 110  | reg. no. | X    | X      | X       | X         | ([bd, An], Xn, od)   |
| Memory Indirect Pre-Indexed                     | 110  | reg. no. | X    | X      | X       | X         | ([bd, An, Xn], od)   |
| Absolute Short                                  | 111  | 000      | X    | X      | X       | X         | (xxx).W              |
| Absolute Long                                   | 111  | 001      | X    | X      | X       | X         | (xxx).L              |
| Program Counter Indirect with Displacement      | 111  | 101      | X    | X      | —       | —         | (d16, PC)            |
| Program Counter Indirect with Index (8-Bit Displacement) | 111 | 011  | X  | X | X   | —     | (d8, PC, Xn)          |
| Program Counter Indirect with Index (Base Displacement) | 111 | 011 | X  | X | X | —   | (bd, PC, Xn)          |
| PC Memory Indirect Post-Indexed                 | 111  | 011      | X    | X      | X       | —         | ([bd, PC], Xn, od)   |
| PC Memory Indirect Pre-Indexed                  | 111  | 011      | X    | X      | X       | —         | ([bd, PC, Xn], od)   |
| Immediate                                       | 111  | 100      | X    | X      | —       | —         | #< data >            |

These categories may be combined so that additional, more restrictive, classifications may be defined. For example, the instruction descriptions use such classifications as alterable memory or data alterable. The former refers to those addressing modes which are both alterable and memory addresses, and the latter refers to addressing modes which are both data and alterable.

---

## Page 236

# B.3 INSTRUCTION DESCRIPTION

The formats of each instruction are given in the following pages. Figure B-1 illustrates what information is given.

## Instruction Name
**ABCD**  
Add

## Operation Description
(see paragraph B.4)  
**Operation:** Source⟶Destination

## Assembler Syntax for this Instruction
**Assembler Syntax:**  
ABCD Dy,Dx  
ABCD -(Ay), -(Ax)  
**Attributes:** Size = (Byte)

## Text Description of Instruction Operation
**Description:** Add the source operand to the destination operand in binary coded decimal arithmetic, and store the result in the destination operand. The operation affects the condition codes in the following ways:  

1. Data register to data register: The operations are performed on bytes specified in the instruction.  
2. Memory to memory: The operation is performed on bytes in memory using the address registers specified in the instruction. This operation is a byte operation only.

## Condition Code Effects (see Appendix A)
**Condition Code:**  

| X | N | Z | V | C |
|---|---|---|---|---|
| * | U | * | U | * |

**N** Undefined.  
**Z** Cleared if the result is nonzero, set if the result is zero.  
**V** Undefined.  
**C** Set if a carry (decimal) was generated.  

**X** Set the same as the carry bit.

Normally the Z condition code is cleared by all results from an operation. This allows portions of the result to form part of a multiple-precision operation.

### Instruction Format:  
|     | 15 | 14 | 13 | 12 | 11 | 10 | 9  |
|-----|----|----|----|----|----|----|----|
|     | 1  | 1  | 0  | 0  | Register | Rx |

### Instruction Fields:
- **Register Rx field** — Specifies the operation.  
  - If R/M = 0, specifies a data register.  
  - If R/M = 1, specifies an address register.  

- **R/M field** — Specifies the operation type:  
  - 0 — The operation is data register to data register.  
  - 1 — The operation is memory to memory.

Meanings and allowed values of the various fields required by the instruction format.

**Figure B-1. Instruction Description Format**

---

## Page 237

# B.4 Operation Description Definitions

The following definitions are used for the operation description in the details of the instruction set.

## Operands:

| Operand             | Description                                      |
|---------------------|--------------------------------------------------|
| An                  | address register                                 |
| Dn                  | data register                                    |
| Rn                  | any data or address register                     |
| PC                  | program counter                                  |
| SR                  | status register                                  |
| CCR                 | condition codes (lower order byte of status register) |
| SSP                 | supervisor stack pointer                         |
| USP                 | user stack pointer                               |
| SP                  | active stack pointer (equivalent to A7)          |
| X                   | extend operand (from condition codes)            |
| Z                   | zero condition code                              |
| V                   | overflow condition code                          |
| Immediate Data      | immediate data from the instruction              |
| d                   | address displacement                             |
| Source              | source contents                                  |
| Destination         | destination contents                             |
| Vector              | location of exception vector                     |
| ea                  | any valid effective address                      |

## Subfields and Qualifiers:

- `<bit>OF<operand>` selects a single bit of the operand
- `<ea>{offset:width}` selects a bit field
- `(<operand>)` the contents of the referenced location
- `<operand>10` the operand is binary coded decimal; operations are to be performed in decimal.
- `(<address register>)` the register indirect operator which indicates that the operand register points to the memory location of the instruction operand. The optional mode qualifiers are `-`, `+`, `(d)` and `(d, ix)`; these are explained in **SECTION 2 DATA/ADDRESSING**.
- `#xxx` or `#<data>` immediate data located with the instruction is the operand.

---

## Page 238

# OPERATIONS

Operations are grouped into binary, unary, and other.

## Binary

These operations are written `<operand> <op> <operand>` where `<op>` is one of the following:

| Operation       | Description                                                                 |
|-----------------|-----------------------------------------------------------------------------|
| →               | the left operand is moved to the right operand                              |
| ↔               | the two operands are exchanged                                              |
| +               | the operands are added                                                      |
| -               | the right operand is subtracted from the left operand                       |
| *               | the operands are multiplied                                                 |
| /               | the first operand is divided by the second operand                          |
| ∧               | the operands are logically ANDed                                            |
| ∨               | the operands are logically ORed                                             |
| ⊕               | the operands are logically exclusively ORed                                 |
| <               | relational test, true if left operand is less than right operand            |
| >               | relational test, true if left operand is greater than right operand         |
| shifted by      | the left operand is shifted or rotated by the number of positions specified |
| rotated by      | by the right operand                                                        |

## Unary

| Operation                 | Description                                                                                |
|---------------------------|--------------------------------------------------------------------------------------------|
| <operand>                 | the operand is logically complemented                                                      |
| <operand> sign-extended   | the operand is sign extended, all bits of the upper portion are made equal to high order bit of the lower portion |
| <operand> tested          | the operand is compared to 0, the results are used to set the condition codes              |

## Other

- **TRAP**: equivalent to Format/Offset Word→(SSP); SSP-2→SSP; PC→(SSP); SSP-4→SSP; SR→(SSP); SSP-2→SSP; (vector)→PC
- **STOP**: enter the stopped state, waiting for interrupts

If `<condition>` then `<operations>` else `<operations>`. The condition is tested. If true, the operations after the “then” are performed. If the condition is false and the optional “else” clause is present, the operations after the “else” are performed. If the condition is false and the optional “else” clause is absent, the instruction performs no operation.

---

## Page 239

# ABCD

## Add Decimal with Extend

### Operation:
Source10 + Destination10 + X → Destination

### Assembler
ABCD Dy,Dx

### Syntax:
ABCD − (Ay), − (Ax)

### Attributes:
Size = (Byte)

### Description:
Add the source operand to the destination operand along with the extend bit, and store the result in the destination location. The addition is performed using binary coded decimal arithmetic. The operands may be addressed in two different ways:

1. **Data register to data register**: The operands are contained in the data registers specified in the instruction.
2. **Memory to memory**: The operands are addressed with the predecrement addressing mode using the address registers specified in the instruction.

This operation is a byte operation only.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | U | * | U | * |

- **N** Undefined.
- **Z** Cleared if the result is non-zero. Unchanged otherwise.
- **V** Undefined.
- **C** Set if a carry (decimal) was generated. Cleared otherwise.
- **X** Set the same as the carry bit.

**NOTE**  
Normally the Z condition code bit is set via programming before the start of an operation. This allows successful tests for zero results upon completion of multiple-precision operations.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |  
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|  
| 1  | 1  | 0  | 0  | Register Rx | 1 | 0 | 0 | 0 | 0 | 0 | R/M | Register Ry |

### Instruction Fields:
- **Register Rx field** — Specifies the destination register:
  - If R/M = 0, specifies a data register
  - If R/M = 1, specifies an address register for the predecrement addressing mode
- **R/M field** — Specifies the operand address mode:
  - 0 — The operation is data register to data register
  - 1 — The operation is memory to memory
- **Register Ry field** — Specifies the source register:
  - If R/M = 0, specifies a data register
  - If R/M = 1, specifies an address register for the predecrement addressing mode

B-6

---

## Page 240

# ADD

## Add

### Operation:
Source + Destination → Destination

### Assembler
ADD `<ea>`,Dn

### Syntax:
Add Dn,`<ea>`

### Attributes:
Size = (Byte, Word, Long)

### Description:
Add the source operand to the destination operand using binary addition, and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. The mode of the instruction indicates which operand is the source and which is the destination as well as the operand size.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a carry is generated. Cleared otherwise.
- **X** Set the same as the carry bit.

### Instruction Format:

```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
| 1 | 1 | 0 | 1 | Register Dn | Op-Mode | Effective Address Mode | Register |
```

### Instruction Fields:
- **Register field** — Specifies any of the eight data registers.
- **Op-Mode field —**

| Byte | Word | Long | Operation            |
|------|------|------|----------------------|
| 000  | 001  | 010  | `<ea>` + `<Dn>` → `<Dn>` |
| 100  | 101  | 110  | `<Dn>` + `<ea>` → `<ea>` |

**Effective Address Field** — Determines addressing mode:
a. If the location specified in a source operand, then all addressing modes are allowed as shown:

---

## Page 241

# ADD

## Add

### Table 1

| Addr. Mode     | Mode       | Register       |
|----------------|------------|----------------|
| Dn             | 000        | reg. number:Dn |
| An*            | 001        | reg. number:An |
| (An)           | 010        | reg. number:An |
| (An)+          | 011        | reg. number:An |
| -(An)          | 100        | reg. number:An |
| (d16,An)       | 101        | reg. number:An |
| (d8,An,Xn)     | 110        | reg. number:An |
| (bd,An,Xn)     | 110        | reg. number:An |
| ([bd,An,Xn],od)| 110        | reg. number:An |

*Word and Long only.

### Table 2

| Addr. Mode     | Mode | Register       |
|----------------|------|----------------|
| (xxx).W        | 111  | 000            |
| (xxx).L        | 111  | 001            |
| #<data>        | 111  | 100            |
| (d16,PC)       | 111  | 010            |
| (d8,PC,Xn)     | 111  | 011            |
| (bd,PC,Xn)     | 111  | 011            |
| ([bd,PC,Xn],od)| 111  | 011            |
| ([bd,PC],Xn,od)| 111  | 011            |

### b. 

If the location specified is a destination operand, then only alterable memory addressing modes are allowed as shown:

#### Table 3

| Addr. Mode     | Mode | Register       |
|----------------|------|----------------|
| Dn             | —    | —              |
| An             | —    | —              |
| (An)           | 010  | reg. number:An |
| (An)+          | 011  | reg. number:An |
| -(An)          | 100  | reg. number:An |
| (d16,An)       | 101  | reg. number:An |
| (d8,An,Xn)     | 110  | reg. number:An |
| (bd,An,Xn)     | 110  | reg. number:An |
| ([bd,An,Xn],od)| 110  | reg. number:An |

#### Table 4

| Addr. Mode     | Mode | Register       |
|----------------|------|----------------|
| (d16,PC)       | —    | —              |
| (d8,PC,Xn)     | —    | —              |
| (bd,PC,Xn)     | —    | —              |
| ([bd,PC,Xn],od)| —    | —              |
| ([bd,PC],Xn,od)| —    | —              |

### Notes

1. If the destination is a data register, then it cannot be specified by using the destination <ea> mode, but must use the destination Dn mode instead.
2. ADDA is used when the destination is an address register. ADDI and ADDQ are used when the source is immediate data. Most assemblers automatically make this distinction.

---

## Page 242

# ADDA

## Add Address

**Operation:**  
Source + Destination → Destination

**Assembler Syntax:**  
ADDA `<ea>,An`

**Attributes:**  
Size = (Word, Long)

**Description:**  
Add the source operand to the destination address register, and store the result in the address register. The size of the operation may be specified to be word or long. The entire destination address register is used regardless of the operation size.

**Condition Codes:**  
Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 1  | Register An | Op-Mode | Effective Address Mode | Register |

## Instruction Fields:

**Register field** — Specifies any of the eight address registers. This is always the destination.

**Op-Mode field** — Specifies the size of the operation:  
011 — word operation. The source operand is sign-extended to a long operand and the operation is performed on the address register using all 32 bits.  
111 — long operation.

**Effective Address field** — Specifies the source operand. All addressing modes are allowed as shown:

| Addr. Mode | Mode | Register         |
|------------|------|------------------|
| Dn         | 000  | reg. number: Dn  |
| An         | 001  | reg. number: An  |
| (An)       | 010  | reg. number: An  |
| (An)+      | 011  | reg. number: An  |
| -(An)      | 100  | reg. number: An  |
| (d16,An)   | 101  | reg. number: An  |
| (d8,An,Xn) | 110  | reg. number: An  |
| (bd,An,Xn) | 110  | reg. number: An  |
| ([bd,An],Xn,od) | 110 | reg. number: An |
| ([bd,An,Xn],od) | 110 | reg. number: An |

| Addr. Mode    | Mode | Register               |
|---------------|------|------------------------|
| (xxx).W       | 111  | 000                    |
| (xxx).L       | 111  | 001                    |
| #\<data>     | 111  | 100                    |
| (d16,PC)      | 111  | 010                    |
| (d8,PC,Xn)    | 111  | 011                    |
| (bd,PC,Xn)    | 111  | 011                    |
| ([bd,PC],Xn,od) | 111 | 011                  |
| ([bd,PC,Xn],od) | 111 | 011                  |

---

## Page 243

# ADDI

## Add Immediate

### Operation
Immediate Data + Destination → Destination

### Assembler Syntax
ADDI #\<data>, \<ea>

### Attributes
Size = (Byte, Word, Long)

### Description
Add the immediate data to the destination operand, and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. The size of the immediate data matches the operation size.

### Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
|   |   |   |   |   |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a carry is generated. Cleared otherwise.
- **X** Set the same as the carry bit.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 1  | 0 | Size | Effective Address |
|    |    |    |    | Word Data | Mode | Register |
|    |    |    |    | Byte Data | |
| Long Data (Includes Previous Word) |

### Instruction Fields

- **Size field** — Specifies the size of the operation:
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
- **Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown:

---

## Page 244

# ADDI

## Add Immediate

| Addr. Mode  | Mode | Register     |
|-------------|------|--------------|
| Dn          | 000  | reg. number: Dn |
| An          | —    | —            |
| (An)        | 010  | reg. number: An |
| (An)+       | 011  | reg. number: An |
| -(An)       | 100  | reg. number: An |
| (d16, An)   | 101  | reg. number: An |
| (d8, An, Xn)| 110  | reg. number: An |
| (bd, An, Xn)| 110  | reg. number: An |
| ([bd, An, Xn], od)| 110  | reg. number: An |
| ([bd, An], Xn, od)| 110  | reg. number: An |

| Addr. Mode  | Mode | Register     |
|-------------|------|--------------|
| (xxx).W     | 111  | 000          |
| (xxx).L     | 111  | 001          |
| #<data>     | —    | —            |
| (d16, PC)   | —    | —            |
| (d8, PC, Xn)| —    | —            |
| (bd, PC, Xn)| —    | —            |
| ([bd, PC, Xn], od)| —  | —        |
| ([bd, PC], Xn, od)| — | —         |

Immediate field — (Data immediately following the instruction):
- If size = 00, then the data is the low order byte of the immediate word.
- If size = 01, then the data is the entire immediate word.
- If size = 10, then the data is the next two immediate words.

---

## Page 245

# ADDQ

## Add Quick

**Operation:** Immediate Data + Destination → Destination

**Assembler Syntax:**  
ADDQ #<data>, <ea>

**Attributes:**  
Size = (Byte, Word, Long)

**Description:**  
Add the immediate data to the operand at the destination location. The data range is from 1 to 8. The size of the operation may be specified to be byte, word, or long. Word and long operations are also allowed on the address registers, in which case the condition codes are not affected. When adding to address registers, the entire destination address register is used, regardless of the operation size.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a carry is generated. Cleared otherwise.
- **X** Set the same as the carry bit.

The condition codes are not affected if the destination is an address register.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 1  | Data  | 0  | Size | Effective Address Mode | Register |

### Instruction Fields:

- **Data field** — Three bits of immediate data, 0, 1-7 representing a range of 8, 1 to 7 respectively.
- **Size field** — Specifies the size of the operation:
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
- **Effective Address field** — Specifies the destination location. Only alterable addressing modes are allowed as shown.

---

## Page 246

# ADDQ
## Add Quick

| Addr. Mode   | Mode | Register       |
|--------------|------|----------------|
| Dn           | 000  | reg. number: Dn |
| An           | 001  | reg. number: An |
| (An)         | 010  | reg. number: An |
| (An)+        | 011  | reg. number: An |
| -(An)        | 100  | reg. number: An |
| (d16, An)    | 101  | reg. number: An |
| (d8, An, Xn) | 110  | reg. number: An |
| (bd, An, Xn) | 110  | reg. number: An |
| ([bd, An, Xn], od) | 110 | reg. number: An |
| ([bd, An], Xn, od) | 110 | reg. number: An |

| Addr. Mode       | Mode | Register |
|------------------|------|----------|
| (xxx).W          | 111  | 000      |
| (xxx).L          | 111  | 001      |
| #<data>          | —    | —        |
| (d16, PC)        | —    | —        |
| (d8, PC, Xn)     | —    | —        |
| (bd, PC, Xn)     | —    | —        |
| ([bd, PC, Xn], od) | —  | —        |
| ([bd, PC], Xn, od) | —  | —        |

---

## Page 247

# ADDX

## Add Extended

### Operation:
Source + Destination + X → Destination

### Assembler
ADDX Dy,Dx

### Syntax:
ADDX –(Ay), –(Ax)

### Attributes:
Size = (Byte, Word, Long)

### Description:
Add the source operand to the destination operand along with the extend bit and store the result in the destination location. The operands may be addressed in two different ways:

1. Data register to data register: the operands are contained in data registers specified in the instruction.
2. Memory to memory: the operands are addressed with the predecrement addressing mode using the address registers specified in the instruction. 

The size of the operation may be specified to be byte, word, or long.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

N Set if the result is negative. Cleared otherwise.  
Z Set if the result is non-zero. Unchanged otherwise.  
V Set if an overflow is generated. Cleared otherwise.  
C Set if a carry is generated. Cleared otherwise.  
X Set the same as the carry bit.

**NOTE**  
Normally the Z condition code bit is set via programming before the start of an operation. This allows successful tests for zero results upon completion of multiple-precision operations.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 1  | Register Rx | 1 | Size | 0 | 0 | R/M | Register Ry | 

— Continued —

---

## Page 248

# ADDX

## Add Extended

### Instruction Fields:

**Register Rx field** — Specifies the destination register:
- If R/M = 0, specifies a data register.
- If R/M = 1, specifies an address register for the predecrement addressing mode.

**Size field** — Specifies the size of the operation:
- 00—byte operation.
- 01—word operation.
- 10—long operation.

**R/M field** — Specifies the operand address mode:
- 0—The operation is data register to data register.
- 1—The operation is memory to memory.

**Register Ry field** — Specifies the source register:
- If R/M = 0, specifies a data register.
- If R/M = 1, specifies an address register for the predecrement addressing mode.

---

## Page 249

# AND

## AND Logical

### Operation
Source∧Destination → Destination

### Assembler
AND `<ea>`,Dn

### Syntax
AND Dn,`<ea>`

### Attributes
Size = (Byte, Word, Long)

### Description
AND the source operand to the destination operand and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. The contents of an address register may not be used as an operand.

### Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
|   | * | * | 0 | 0 |

- **N** Set if the most significant bit of the result is set. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 0  | Register Dn | Op-Mode | Effective Address Mode | Register |

### Instruction Fields
- **Register field** — Specifies any of the eight data registers.
- **Op-Mode field**

| Byte | Word | Long | Operation                                  |
|------|------|------|--------------------------------------------|
| 000  | 001  | 010  | `<ea>`∧`<Dn>`→Dn                           |
| 100  | 101  | 110  | `<Dn>`∧`<ea>`→`ea`                         |

**Effective Address field** — Determines addressing mode:
If the location specified is a source operand then only data addressing modes are allowed as shown:

---

## Page 250

# AND

## AND Logical

| Addr. Mode       | Mode | Register       |
|------------------|------|----------------|
| Dn               | 000  | reg. number: Dn|
| An               | —    | —              |
| (An)             | 010  | reg. number: An|
| (An)+            | 011  | reg. number: An|
| −(An)            | 100  | reg. number: An|
| (d16, An)        | 101  | reg. number: An|
| (d8, An, Xn)     | 110  | reg. number: An|
| (bd, An, Xn)     | 110  | reg. number: An|
| ([bd, An, Xn], od)| 110 | reg. number: An|
| ([bd, An], Xn, od)| 110 | reg. number: An|

| Addr. Mode       | Mode | Register          |
|------------------|------|-------------------|
| (xxx).W          | 111  | 000               |
| (xxx).L          | 111  | 001               |
| #<data>          | 111  | 100               |
| (d16, PC)        | 111  | 010               |
| (d8, PC, Xn)     | 111  | 011               |
| (bd, PC, Xn)     | 111  | 011               |
| ([bd, PC, Xn], od)| 111 | 011               |
| ([bd, PC], Xn, od)| 111 | 011               |

If the location specified is a destination operand then only alterable memory addressing modes are allowed as shown:

| Addr. Mode       | Mode | Register         |
|------------------|------|------------------|
| Dn               | —    | —                |
| An               | —    | —                |
| (An)             | 010  | reg. number: An  |
| (An)+            | 011  | reg. number: An  |
| −(An)            | 100  | reg. number: An  |
| (d16, An)        | 101  | reg. number: An  |
| (d8, An, Xn)     | 110  | reg. number: An  |
| (bd, An, Xn)     | 110  | reg. number: An  |
| ([bd, An, Xn], od)| 110 | reg. number: An  |
| ([bd, An], Xn, od)| 110 | reg. number: An  |

| Addr. Mode       | Mode | Register          |
|------------------|------|-------------------|
| (xxx).W          | 111  | 000               |
| (xxx).L          | 111  | 001               |
| #<data>          | —    | —                 |
| (d16, PC)        | —    | —                 |
| (d8, PC, Xn)     | —    | —                 |
| (bd, PC, Xn)     | —    | —                 |
| ([bd, PC, Xn], od)| —   | —                 |
| ([bd, PC], Xn, od)| —   | —                 |

**Notes:**  
1. If the destination is a data register, then it cannot be specified by using the destination <ea> mode, but must use the destination Dn mode instead.  
2. ANDI is used when the source is immediate data. Most assemblers automatically make this distinction.

---

## Page 251

# ANDI

## AND Immediate

**Operation:** Immediate Data ∧ Destination → Destination

**Assembler Syntax:** ANDI #<data>, <ea>

**Attributes:** Size = (Byte, Word, Long)

**Description:** AND the immediate data to the destination operand and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. The size of the immediate data matches the operation size.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| — | * | * | 0 | 0 |

- **N** Set if the most significant bit of the result is set. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 1  | 0 | Size | Effective Address Mode | Register |

## Instruction Fields:

Size field — Specifies the size of the operation:
- 00—byte operation.
- 01—word operation.
- 10—long operation.

Effective Address field — Specifies the destination operand. Only data alterable addressing modes are allowed as shown.

---

B-18

---

## Page 252

# ANDI

## AND Immediate

| Addr. Mode       | Mode | Register     |
|------------------|------|--------------|
| Dn               | 000  | reg. number: Dn |
| An               | —    | —            |
| (An)             | 010  | reg. number: An |
| (An)+            | 011  | reg. number: An |
| -(An)            | 100  | reg. number: An |
| (d16,An)         | 101  | reg. number: An |
| (d8,An,Xn)       | 110  | reg. number: An |
| (bd,An,Xn)       | 110  | reg. number: An |
| ([bd,An,Xn],od)  | 110  | reg. number: An |
| ([bd,An],Xn,od)  | 110  | reg. number: An |

| Addr. Mode       | Mode | Register     |
|------------------|------|--------------|
| (xxx).W          | 111  | —            |
| (xxx).L          | 111  | 001          |
| #\<data\>        | —    | —            |
| (d16,PC)         | —    | —            |
| (d8,PC,Xn)       | —    | —            |
| (bd,PC,Xn)       | —    | —            |
| ([bd,PC,Xn],od)  | —    | —            |
| ([bd,PC],Xn,od)  | —    | —            |

Immediate field — (Data immediately following the instruction):  
If size = 00, then the data is the low order byte of the immediate word.  
If size = 01, then the data is the entire immediate word.  
If size = 10, then the data is the next two immediate words.

---

## Page 253

# ANDI to CCR

## AND Immediate to Condition Codes

**Operation:**  
Source ∧ CCR → CCR

**Assembler Syntax:**  
ANDI #<data>, CCR

**Attributes:**  
Size = (Byte)

**Description:**  
AND the immediate operand with the condition codes and store the result in the low-order byte of the status register.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Cleared if bit 3 of immediate operand is zero. Unchanged otherwise.
- **Z** Cleared if bit 2 of immediate operand is zero. Unchanged otherwise.
- **V** Cleared if bit 1 of immediate operand is zero. Unchanged otherwise.
- **C** Cleared if bit 0 of immediate operand is zero. Unchanged otherwise.
- **X** Cleared if bit 4 of immediate operand is zero. Unchanged otherwise.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 0  | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 1 | 1 | 0 |
| 0  | 0  | 0  | 0  | 0  | 0  | 0 | 0 | 0 | 0 | Byte Data (8 Bits)  |

---

## Page 254

# ANDI to SR

## AND Immediate to the Status Register  
(Privileged Instruction)

### Operation:
If supervisor state  
then Source ∧ SR → SR  
else TRAP

### Assembler Syntax:
ANDI #<data>,SR

### Attributes:
Size = (Word)

### Description:
AND the immediate operand with the contents of the status register and store the result in the status register. All bits of the status register are affected.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Cleared if bit 3 of immediate operand is zero. Unchanged otherwise.
- **Z** Cleared if bit 2 of immediate operand is zero. Unchanged otherwise.
- **V** Cleared if bit 1 of immediate operand is zero. Unchanged otherwise.
- **C** Cleared if bit 0 of immediate operand is zero. Unchanged otherwise.
- **X** Cleared if bit 4 of immediate operand is zero. Unchanged otherwise.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 0  | 1 | 0 | 0 | 1 | 1 | 1 | 1 | 1 | 0 | 0 |

Word Data (16 Bits)

---

## Page 255

# ASL, ASR

## Arithmetic Shift

### Operation
Destination Shifted by `<count>` → Destination

### Assembler
ASd Dx,Dy

### Syntax
- ASd #`<data>`,Dy
- ASd `<ea>`

where d is direction, L or R

### Attributes
Size = (Byte, Word, Long)

### Description
Arithmetically shift the bits of the operand in the direction (L or R) specified. The carry bit receives the last bit shifted out of the operand. The shift count for the shifting of a register may be specified in two different ways:

1. Immediate: the shift count is specified in the instruction (shift range, 1-8).
2. Register: the shift count is contained in a data register specified in the instruction (shift count is modulo 64).

The size of the operation may be specified to be byte, word, or long. The content of memory may be shifted one bit only, and the operand size is restricted to a word.

For ASL, the operand is shifted left; the number of positions shifted is the shift count. Bits shifted out of the high order bit go to both the carry and the extend bits; zeroes are shifted into the low order bit. The overflow bit indicates if any sign changes occur during the shift.

### Diagram

#### ASL:
```
  C <---- Operand <---- 0
      X <----
```

For ASR, the operand is shifted right; the number of positions shifted is the shift count. Bits shifted out of the low order bit go to both the carry and the extend bits; the sign bit (MSB) is replicated into the high order bit.

#### ASR:
```
MSB ----> Operand ----> C
           ----> X
```

Continued...

---

## Page 256

# ASL, ASR

## Arithmetic Shift

### Condition Codes:

| X | N | Z | V | X |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the most significant bit of the result is set. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if the most significant bit is changed at any time during the shift operation. Cleared otherwise.
- **C** Set according to the last bit shifted out of the operand. Cleared for a shift count of zero.
- **X** Set according to the last bit shifted out of the operand. Unaffected for a shift count of zero.

### Instruction Format (Register Shifts):

```
15  14  13  12  11  10  9   8   7   6   5   4   3  2  1  0
  1   1   1   0   Count   dr  Size  i/r  0  0  Register
```

### Instruction Fields (Register Shifts):

- **Count/Register field** — Specifies shift count or register where count is located:
  - If i/r = 0, the shift count is specified in this field. The values 0, 1-7 represent a range of 8, 1 to 7 respectively.
  - If i/r = 1, the shift count (modulo 64) is contained in the data register specified in this field.

- **dr field** — Specified the direction of the shift:
  - 0—shift right.
  - 1—shift left.

- **Size field** — Specifies the size of the operation:
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.

- **i/r field** —
  - If i/r = 0, specifies immediate shift count.
  - If i/r = 1, specifies register shift count.

- **Register field** — Specifies a data register whose content is to be shifted.

---

## Page 257

# ASL, ASR

## Arithmetic Shift

### Instruction Format (Memory Shifts):

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
 1   1   1   0   0  0  dr  1  1       Effective Address
                         Mode          | Register
```

### Instruction Fields (Memory Shifts):

- **dr field** — Specifies the direction of the shift:  
  0 = shift right  
  1 = shift left

- **Effective Address field** — Specifies the operand to be shifted. Only memory alterable addressing modes are allowed as shown:

| Addr. Mode         | Mode | Register      |
|--------------------|------|---------------|
| Dn                 | —    | —             |
| An                 | —    | —             |
| (An)               | 010  | reg. number:An|
| (An)+              | 011  | reg. number:An|
| -(An)              | 100  | reg. number:An|
| (d16, An)          | 101  | reg. number:An|
| (d8, An, Xn)       | 110  | reg. number:An|
| (bd, An, Xn)       | 110  | reg. number:An|
| ([bd, An, Xn], od) | 110  | reg. number:An|
| ([bd, An], Xn, od) | 110  | reg. number:An|

| Addr. Mode         | Mode | Register      |
|--------------------|------|---------------|
| (xxx).W            | 111  | 000           |
| (xxx).L            | 111  | 001           |
| #<data>            | —    | —             |
| (d16, PC)          | —    | —             |
| (d8, PC, Xn)       | —    | —             |
| (bd, PC, Xn)       | —    | —             |
| ([bd, PC, Xn], od) | —    | —             |
| ([bd, PC], Xn, od) | —    | —             |

---

## Page 258

# Bcc

## Branch Conditionally

**Operation:**  
If (condition true) then PC + d → PC

**Assembler Syntax:**  
Bcc `<label>`

**Attributes:**  
Size = (Byte, Word, Long)

**Description:**  
If the specified condition is met, program execution continues at location (PC) + displacement. The displacement is a twos complement integer which counts the relative distance in bytes. The value in the PC is the sign-extended instruction location plus two. If the 8-bit displacement in the instruction word is zero, then the 16-bit displacement (word immediately following the instruction) is used. If the 8-bit displacement in the instruction word is all ones ($FF), then the 32-bit displacement (long word immediately following the instruction) is used. "cc" may specify the following conditions:

| CC   |                                   |     |           |                 |
|------|-----------------------------------|-----|-----------|-----------------|
| CC   | carry clear                       | 0100| C         |                 |
| CS   | carry set                         | 0101| C         |                 |
| EQ   | equal                             | 0111| Z         |                 |
| GE   | greater or equal                  | 1100| N▪V+▪N▪V  |                 |
| GT   | greater than                      | 1110| N▪V▪Z+▪N▪V▪Z |              |
| HI   | high                              | 0010| C▪Z       |                 |
| LE   | less or equal                     | 1111| Z+N▪V+▪N▪V   |              |
| LS   | low or same                       | 0011| C+Z       |                 |
| LT   | less than                         | 1011| N▪V+▪N▪V |                 |
| MI   | minus                             | 1011| N         |                 |
| NE   | not equal                         | 0110| Z         |                 |
| PL   | plus                              | 0100| N         |                 |
| VC   | overflow clear                    | 1000| V         |                 |
| VS   | overflow set                      | 1001| V         |                 |

**Condition Codes:**  
Not affected.

**Instruction Fields:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|
| 0  | 1  | 1  | 0  | Condition | 8-Bit Displacement |

- 16-Bit Displacement if 8-Bit Displacement = $00
- 32-Bit Displacement if 8-Bit Displacement = $FF

**Instruction Format:**  
- **Condition field** — One of fourteen conditions discussed in description.
- **8-Bit Displacement field** — Twos complement integer specifying the relative distance (in bytes) between the branch instruction and the next instruction to be executed if the condition is met.
- **16-Bit Displacement field** — Allows a larger displacement than 8 bits. Used only if the 8-bit displacement is equal to $00.
- **32-Bit Displacement field** — Allows a larger displacement than 16 bits. Used only if the 8-bit displacement is equal to $FF.

**Note:**  
A short branch to the immediately following instruction cannot be generated, because it would result in a zero offset, which forces a word branch instruction definition.

---

## Page 259

# BCHG

## Test a Bit and Change

**Operation:**  
~(<bit number> of Destination) → Z;  
~(<bit number> of Destination) → <bit number> of Destination

**Assembler** BCHG Dn,<ea>  
**Syntax:** BCHG #<data>,<ea>  
**Attributes:** Size = (Byte, Long)

## Description

A bit in the destination operand is tested and the state of the specified bit is reflected in the Z condition code. After the test, the state of the specified bit is changed in the destination. If a data register is the destination, then the bit numbering is modulo 32 allowing bit manipulation on all bits in a data register. If a memory location is the destination, a byte is read from that location, the bit operation is performed using the bit number, modulo 8, and the byte is written back to the location. In all cases, bit zero refers to the least significant bit. The bit number for this operation may be specified in two different ways:

1. **Immediate** — the bit number is specified in a second word of the instruction. 
2. **Register** — the bit number is contained in a data register specified in the instruction.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| — | — | * | — | — |

- **N** Not affected.
- **Z** Set if the bit tested is zero. Cleared otherwise.
- **V** Not affected.
- **C** Not affected.
- **X** Not affected.

## Instruction Format (Bit Number Dynamic specified by a register)

| 15 | 14 | 13 | 12 | 11  | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3    | 2      | 1 | 0 |
|----|----|----|----|-----|----|---|---|---|---|---|---|------|--------|---|---|
| 0  | 0  | 0  | 0  | Register | Dn | 1 | 0 | 1 | Mode | Effective Address | Register |

## Instruction Fields (Bit Number Dynamic)

- **Register field** — Specifies the data register whose content is the bit number.
- **Effective Address field** — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

---

## Page 260

# BCHG

## Test a Bit and Change

| Addr. Mode  | Mode | Register        | Addr. Mode        | Mode | Register    |
|-------------|------|-----------------|-------------------|------|-------------|
| Dn *        | 000  | reg. number:Dn  | (xxx).W           | 111  | 000         |
| An          | —    | —               | (xxx).L           | 111  | 001         |
| (An)        | 010  | reg. number:An  | #<data>           | —    | —           |
| (An)+       | 011  | reg. number:An  |                   |      |             |
| -(An)       | 100  | reg. number:An  |                   |      |             |
| (d16,An)    | 101  | reg. number:An  | (d16,PC)          | —    | —           |
| (d8,An,Xn)  | 110  | reg. number:An  | (d8,PC,Xn)        | —    | —           |
| (bd,An,Xn)  | 110  | reg. number:An  | (bd,PC,Xn)        | —    | —           |
| ([bd,An],Xn,od) | 110 | reg. number:An | ([bd,PC,Xn],od)   | —    | —           |
| ([bd,An,Xn],od) | 110 | reg. number:An | ([bd,PC],Xn,od)   | —    | —           |

\* Long only; all others are byte only.

## Instruction Format (Bit Number Static, specified as immediate data):

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|----|----|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 0  | 0  | 0  | 0  | 0  | 1 | Effective Address |
| 0  | 0  | 0  | 0  | 1  | 0  | 0  | 0  | 0  | 0  | 0 | Mode | Register    |
| 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0 | Bit Number       |

## Instruction Fields (Bit Number Static):

Effective Address field — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

| Addr. Mode  | Mode | Register        | Addr. Mode        | Mode | Register    |
|-------------|------|-----------------|-------------------|------|-------------|
| Dn *        | 000  | reg. number:Dn  | (xxx).W           | 111  | 000         |
| An          | —    | —               | (xxx).L           | 111  | 001         |
| (An)        | 010  | reg. number:An  | #<data>           | —    | —           |
| (An)+       | 011  | reg. number:An  |                   |      |             |
| -(An)       | 100  | reg. number:An  |                   |      |             |
| (d16,An)    | 101  | reg. number:An  | (d16,PC)          | —    | —           |
| (d8,An,Xn)  | 110  | reg. number:An  | (d8,PC,Xn)        | —    | —           |
| (bd,An,Xn)  | 110  | reg. number:An  | (bd,PC,Xn)        | —    | —           |
| ([bd,An],Xn,od) | 110 | reg. number:An | ([bd,PC,Xn],od)   | —    | —           |
| ([bd,An,Xn],od) | 110 | reg. number:An | ([bd,PC],Xn,od)   | —    | —           |

\* Long only; all others are byte only.

Bit Number field — Specifies bit numbers.

B-27

---

## Page 261

# BCLR

## Test a Bit and Clear

**Operation**:  
~(<bit number> of Destination) → Z;  
0 → <bit number> of Destination

**Assembler**:  
BCLR Dn,<ea>  
**Syntax**:  
BCLR #<data>,<ea>

**Attributes**:  
Size = (Byte, Long)

**Description**:  
A bit in the destination operand is tested and the state of the specified bit is reflected in the Z condition code. After the test, the specified bit is cleared in the destination. If a data register is the destination, then the bit numbering is modulo 32 allowing bit manipulation on all bits in a data register. If a memory location is the destination, a byte is read from that location, the bit operation performed using the bit number, modulo 8, and the byte written back to the location. In all cases, bit zero refers to the least significant bit. The bit number for this operation may be specified in two different ways:  
1. Immediate — the bit number is specified in a second word of the instruction.  
2. Register — the bit number is contained in a data register specified in the instruction.

**Condition Codes**:

| X | N | Z | V | C |
|---|---|---|---|---|
| — | — | * | — | — |

N Not affected.  
Z Set if the bit tested is zero. Cleared otherwise.  
V Not affected.  
C Not affected.  
X Not affected.

**Instruction Format** (Bit Number Dynamic, specified in a register):

| 15  | 14 | 13 | 12 | 11 | 10 | 9 | 8  | 7 | 6 | 5 | 4 | 3   | 2 | 1 | 0 |
|-----|----|----|----|----|----|---|----|---|---|---|---|-----|---|---|---|
| 0   | 0  | 0  | 0  | Register Dn | 1 | 1 | 0  | Effective Address Mode | Register |

**Instruction Fields** (Bit Number Dynamic):  
Register field — Specifies the data register whose content is the bit number.  
Effective Address field — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

---

## Page 262

# BCLR

Test a Bit and Clear

| Addr. Mode    | Mode | Register       | Addr. Mode   | Mode | Register       |
|---------------|------|----------------|--------------|------|----------------|
| Dn *          | 000  | reg. number:Dn | (xxx).W      | 111  | 000            |
| An            | —    | —              | (xxx).L      | 111  | 001            |
| (An)          | 010  | reg. number:An | #<data>      | —    | —              |
| (An)+         | 011  | reg. number:An |              |      |                |
| -(An)         | 100  | reg. number:An |              |      |                |
| (d16,An)      | 101  | reg. number:An | (d16,PC)     | —    | —              |
| (d8,An,Xn)    | 110  | reg. number:An | (d8,PC,Xn)   | —    | —              |
| (bd,An,Xn)    | 110  | reg. number:An | (bd,PC,Xn)   | —    | —              |
| ([bd,An,Xn],od) | 110 | reg. number:An | ([bd,PC,Xn],od) | — | —             |
| ([bd,An],Xn,od) | 110 | reg. number:An | ([bd,PC],Xn,od) | — | —             |

*Long only; all others are byte only

## Instruction Format

(Bit Number Static, specified as immediate data):

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 1  | 0 | 0 | 1 | 0 | Effective Address  |
| Mode                                    | Register               |
| 0  | 0  | 0  | 0                   | Bit Number   |

## Instruction Fields

(Bit Number Static):

Effective Address field — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

| Addr. Mode    | Mode | Register       | Addr. Mode   | Mode | Register       |
|---------------|------|----------------|--------------|------|----------------|
| Dn *          | 000  | reg. number:Dn | (xxx).W      | 111  | 000            |
| An            | —    | —              | (xxx).L      | 000  | 001            |
| (An)          | 010  | reg. number:An | #<data>      | —    | —              |
| (An)+         | 011  | reg. number:An |              |      |                |
| -(An)         | 100  | reg. number:An |              |      |                |
| (d16,An)      | 101  | reg. number:An | (d16,PC)     | —    | —              |
| (d8,An,Xn)    | 110  | reg. number:An | (d8,PC,Xn)   | —    | —              |
| (bd,An,Xn)    | 110  | reg. number:An | (bd,PC,Xn)   | —    | —              |
| ([bd,An,Xn],od) | 110 | reg. number:An | ([bd,PC,Xn],od) | — | —             |
| ([bd,An],Xn,od) | 110 | reg. number:An | ([bd,PC],Xn,od) | — | —             |

*Long only; all others are byte only.

Bit Number field — Specifies the bit number.

---

## Page 263

# BFCHG

## Test Bit Field and Change

### Operation:
~(<bit field> of Destination) → <bit field> of Destination

### Assembler Syntax:
BFCHG `<ea>` {offset:width}

### Attributes:
Unsized

### Description:
Complement a bit field at the specified effective address location. The condition codes are set according to the value in the field before it is changed.

The field selection is specified by a field offset and field width. The field offset denotes the starting bit of the field. The field width determines the number of bits to be included in the field.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the most significant bit of the field is set. Cleared otherwise.
- **Z** Set if all bits of the field are zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 1  | 0  | 1  | 0 | 1 | `1` | Mode | Register |
| 0  | 0  | 0  | 0  |   Do   | Offset | Dw | Width |

### Instruction Fields:
- **Effective Address field** — Specifies the base location for the bit field. Only data register direct or alterable control addressing modes are allowed, as shown below:
  
  - **Do field** — Determines how the field offset is specified.
    - `0`—the field offset is in the Offset field.
    - `1`—bits [8:6] of the extension word specify a data register which contains the offset; bits [10:9] are 0.
  
- **Offset field** — Specifies the field offset, depending on Do.
  - If Do = `0`—the Offset field is an immediate operand; the operand value is in the range 0-31, specifying a field offset of 0-31.
  - If Do = `1`—the Offset field specifies a data register which contains the offset. The value is in the range −2^(31) to 2^(31 − 1).

*B-30*

---

## Page 264

# BGCHG

## Test Bit Field and Change

Dw field — Determines how the field width is specified.  
0 — the field width is in the Width field.  
1 — bits [2:0] of the extension word specify a data register which contains the width; bits [3:4] are 0.  
Width field — Specifies the field width, depending on Dw.  
If Dw = 0 — the Width field is an immediate operand; the operand value is in the range 0, 1-31 specifying a field width of 32, 1-31 respectively.  
If Dw = 1 — the Width field specifies a data register which contains the width. The operand value is taken modulo 32, with values 0, 1-31 specifying a field width of 32, 1-31.  

| Addr. Mode         | Mode | Register        |
|--------------------|------|-----------------|
| Dn                 | 000  | reg. number: Dn |
| An                 | —    | —               |
| (An)               | 010  | reg. number: An |
| (An)+              | —    | —               |
| -(An)              | —    | —               |
| (d16,An)           | 101  | reg. number: An |
| (d8,An,Xn)         | 110  | reg. number: An |
| (bd,An,Xn)         | 110  | reg. number: An |
| ([bd,An,Xn],od)    | 110  | reg. number: An |
| ([bd,An],Xn,od)    | 110  | reg. number: An |

| Addr. Mode         | Mode | Register        |
|--------------------|------|-----------------|
| (xxx).W            | 111  | 000             |
| (xxx).L            | 111  | 001             |
| #<data>            | —    | —               |
| (d16,PC)           | —    | —               |
| (d8,PC,Xn)         | —    | —               |
| (bd,PC,Xn)         | —    | —               |
| ([bd,PC,Xn],od)    | —    | —               |
| ([bd,PC],Xn,od)    | —    | —               |

---

## Page 265

# BFCLR

## Test Bit Field and Clear

**Operation:**  
0 → <bit field> of Destination

**Assembler Syntax:**  
BFCLR <ea> {offset:width}

**Attributes:**  
Unsized

**Description:**  
Clear a bit field at the specific effective address location. The condition codes are set according to the value in the field before it is cleared.

The field selection is specified by a field offset and field width. The field offset denotes the starting bit of the field. The field width determines the number of bits to be included in the field.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the most significant bit of the field is set. Cleared otherwise.
- **Z** Set if all bits of the field are zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 0  | 1  | 1  | 0 | 0 | 1 | 1 |   |   |   |   |   |   |

|     |     |     |     | Effective Address          |  Mode  |  Register  |
|-----|-----|-----|-----|----------------------------|--------|------------|
| 0   | 0   | 0   | 0   | | Do | Offset | Dw | Width |

## Instruction Fields:

**Effective Address field** — Specifies the base location for the bit field. Only data register direct or alterable control addressing modes are allowed, as shown below:

- **Do field** — Determines how the field offset is specified.  
  0—the field offset is in the Offset field.  
  1—bits [8:6] of the extension word specify a data register which contains the offset; bits [10:9] are 0.

- **Offset field** — Specifies the field offset, depending on Do.  
  If Do = 0—the Offset field is an immediate operand; the operand value is in the range 0-31, specifying a field offset of 0-31.  
  If Do = 1—the Offset field specifies a data register which contains the offset. The value is in the range – 2^31 to 2^31 – 1.  

B-32

---

## Page 266

# BFCLR

### Test Bit Field and Clear

Dw field — Determines how the field width is specified.  
0—the field width is in the Width field.  
1—bits [2:0] of the extension word specify a data register which contains the width; bits [4:3] are 0.  

Width field — Specifies the field width, depending on Dw.  
If Dw = 0—the Width field is an immediate operand; the operand value is in the range 0, 1-31 specifying a field width of 32, 1-31.  
If Dw = 1—the Width field specifies a data register which contains the width. The operand value is taken modulo 32, with values 0, 1-31 specifying a field width of 32, 1-31.  

| Addr. Mode | Mode | Register       |
|------------|------|----------------|
| Dn         | 000  | reg. number: Dn|
| An         | —    | —              |
| (An)       | 010  | reg. number: An|
| (An)+      | —    | —              |
| -(An)      | —    | —              |
| (d16, An)  | 101  | reg. number: An|
| (d8, An, Xn)| 110 | reg. number: An|
| (bd, An, Xn)| 110 | reg. number: An|
| ([bd, An], Xn, od)| 110 | reg. number: An|

| Addr. Mode | Mode | Register       |
|------------|------|----------------|
| (xxx).W    | 111  | 000            |
| (xxx).L    | 111  | 001            |
| # <data>   | —    | —              |
| (d16, PC)  | —    | —              |
| (d8, PC, Xn)| —   | —              |
| (bd, PC, Xn)| —   | —              |
| ([bd, PC], Xn, od)| — | —          |

---

## Page 267

# BFEXTS

**Extract Bit Field Signed**

## Operation:
`<bit field> of Source → Dn`

## Assembler Syntax:
`BFEXTS <ea> {offset:width},Dn`

## Attributes:
Unsized

## Description:
Extract a bit field from the specified effective address location, sign extend to 32 bits, and load the result into the destination data register.

The field selection is specified by a field offset and field width. The field offset denotes the starting bit of the field. The field width determines the number of bits to be included in the field.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| – | * | * | 0 | 0 |

- **N** Set if the most significant bit of the field is set. Cleared otherwise.
- **Z** Set if all bits of the field are zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 0  | 1  | 0  | 1 | 1 | 1 | 1 | Effective Address | Mode | Register |
| 0  | Register | Do | Offset | D\_w | Width |

## Instruction Fields:
- **Effective Address field** — Specifies the base location for the bit field. Only data register direct or control addressing modes are allowed as shown below:
- **Register field** — Specifies the destination register.
- **Do field** — Determines how the field offset is specified.
  - 0 — the field offset is in the Offset field.
  - 1 — bits [8:6] of the extension word specify a data register which contains the offset; bits [10:9] are 0.
- **Offset field** — Specifies the field offset, depending on Do.
  - If Do = 0 — the Offset field is an immediate operand; the operand value is in the range 0-31, specifying a field offset of 0-31.
  - If Do = 1 — the Offset field specifies a data-register which contains the offset. The value is in the range – 2^31 to 2^31 – 1.

---

## Page 268

# BFEXTS

## Extract Bit Field Signed

Dw field — Determines how the field width is specified.
- 0 — the field width is in the Width field.
- 1 — bits [2:0] of the extension word specify a data register which contains the width; bits [4:3] are 0.

Width field — Specifies the field width, depending on Dw.
- If Dw = 0 — the Width field is an immediate operand; the operand value is in the range 0, 1-31, specifying a field width of 32, 1-31.
- If Dw = 1 — the Width field specifies a data register which contains the width. The operand value is taken modulo 32, with values 0, 1-31 specifying a field width of 32, 1-31.

| Addr. Mode   | Mode           | Register      |
|--------------|----------------|---------------|
| Dn           | 000            | reg. number: Dn |
| An           | —              | —             |
| (An)         | 010            | reg. number: An |
| (An)+        | —              | —             |
| -(An)        | —              | —             |
| (d16,An)     | 101            | reg. number: An |
| (d8,An,Xn)   | 110            | reg. number: An |
| (bd,An,Xn)   | 110            | reg. number: An |
| (bd,An,Xn,od)| 110            | reg. number: An |
| ([bd,An],Xn,od)| 110          | reg. number: An |

| Addr. Mode       | Mode | Register    |
|------------------|------|-------------|
| (xxx).W          | 111  | 000         |
| (xxx).L          | 111  | 001         |
| #<data>          | —    | —           |
| (d16,PC)         | 111  | 010         |
| (d8,PC,Xn)       | 111  | 011         |
| (bd,PC,Xn)       | 111  | 011         |
| (bd,PC,Xn,od)    | 111  | 011         |
| ([bd,PC],Xn,od)  | 111  | 011         |

---

## Page 269

# BFEXTU

## Extract Bit Field Unsigned

### Operation:
<bit field> of Source → Dn

### Assembler Syntax:
BFEXTS \<ea> \{offset:width\},Dn

### Attributes:
Unsized

### Description:
Extract a bit field from the specified effective address location, zero extend to 32 bits, and load the results into the destination data register.

The field selection is specified by a field offset and field width. The field offset denotes the starting bit of the field. The field width determines the number of bits to be included in the field.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| — | * | * | 0 | 0 |

N: Set if the most significant bit of the source field is set. Cleared otherwise.  
Z: Set if all bits of the field are zero. Cleared otherwise.  
V: Always cleared.  
C: Always cleared.  
X: Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 1  | 0  | 0  | 1 | 1 | 1 | Mode | Register |
| 0  | Register | Do | Offset | Dw | Width |

### Instruction Fields:
- **Effective Address field** — Specifies the base location for the bit field. Only data register direct or control addressing modes are allowed as shown below:
- **Register field** — Specifies the destination data register.
- **Do field** — Determines how the field offset is specified.
  - 0— the field offset is in the Offset field.
  - 1— bits [8:6] of the extension word specify a data register which contains the offset; bits [10:9] are 0.
- **Offset field** — Specifies the field offset, depending on Do.
  - If Do = 0— the Offset field is an immediate operand; the operand value is in the range 0-31, specifying a field offset of 0-31.
  - If Do = 1— the Offset field specifies a data register which contains the offset. The value is in the range -2^31 to 2^31 - 1. 

B-36

---

## Page 270

# BFEXTU

## Extract Bit Field Unsigned

Dw field — Determines how the field width is specified.  
0—the field width is in the Width field.  
1—bits [2:0] of the extension word specify a data register which contains the width; bits [4:3] are 0.

Width field — Specifies the field width, depending on Dw.  
If Dw = 0—the Width field is an immediate operand; the operand value is in the range 0, 1-31, specifying a field width of 32, 1-31.  
If Dw = 1—the Width field specifies a data register which contains the width. The operand value is taken modulo 32, with values 0, 1-31 specifying a field width of 32, 1-31.

| Addr. Mode        | Mode          | Register       |
|-------------------|---------------|----------------|
| Dn                | 000           | reg. number: Dn|
| An                | -             | -              |
| (An)              | 010           | reg. number: An|
| (An)+             | -             | -              |
| -(An)             | -             | -              |
| (d16,An)          | 101           | reg. number: An|
| (d8,An,Xn)        | 110           | reg. number: An|
| (bd,An,Xn)        | 110           | reg. number: An|
| ([bd,An],Xn,od)   | 110           | reg. number: An|
| ([bd,An,Xn],od)   | 110           | reg. number: An|

| Addr. Mode        | Mode          | Register       |
|-------------------|---------------|----------------|
| (xxx).W           | 111           | 000            |
| (xxx).L           | 111           | 001            |
| #<data>           | -             | -              |
| (d16,PC)          | 111           | 010            |
| (d8,PC,Xn)        | 111           | 011            |
| (bd,PC,Xn)        | 111           | 011            |
| ([bd,PC],Xn,od)   | 111           | 011            |
| ([bd,PC,Xn],od)   | 111           | 011            |

---

## Page 271

# BFFFO

## Find First One in Bit Field

### Operation:
`<bit field> of Source Bit Scan➝Dn`

### Assembler Syntax:
`BFFFO <ea> {offset:width},Dn`

### Attributes:
Unsized

### Description:
The source operand is searched for the most significant bit position that contains a set bit. The bit offset of that bit is then placed in Dn. If no bit of the bit field is set, the value of Dn is the field offset plus field width. The condition codes are set according to the bit field operand.

The field selection is specified by a field offset and field width. The field offset denotes the starting bit of the field. The field width determines the number of bits to be included in the field.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the most significant bit of the field is set. Cleared otherwise.
- **Z** Set if all bits of the field are zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not Affected.

### Instruction Format:

```
15  14  13  12  11  10  9   8   7  6  5  4  3  2  1  0
1   1   1   0   1   1  0   1   1  1  Mode    Register
0   Register    D0      Offset  Dw  Width
```

### Instruction Fields:

**Effective Address field** — Specifies the base location for the bit field. Only data register direct or control addressing modes are allowed as shown below:

**Register field** — Specifies the destination data register operand.

**D0 field** — Determines how the field offset is specified.
- 0—the field offset is in the Offset field.
- 1—bits [8:6] of the extension word specify a data register which contains the offset; bits [10:9] are 0.

**Offset field** — Specifies the field offset, depending on D0.
- If D0 = 0—the Offset field is an immediate operand; the operand value is in the range 0-31, specifying a field offset of 0-31.
- If D0 = 1—the Offset field specifies a data register which contains the offset. The value is in the range –2³¹ to 2³¹ – 1.

---

## Page 272

# BFFFO

## Find First One in Bit Field

Dw field — Determines how the field width is specified.

0—the field width is in the Width field.  
1—bits [2:0] of the extension word specify a data register which contains the width; bits [4:3] are 0.

Width field — Specifies the field width, depending on Dw.

If Dw = 0—the Width field is an immediate operand; the operand value is in the range 0, 1-31, specifying a field width of 32, 1-31.  
If Dw = 1—the Width field specifies a data register which contains the width. The operand value is taken modulo 32, with values 0, 1-31 specifying a field width of 32, 1-31.  

| Addr. Mode   | Mode | Register       | Addr. Mode        | Mode | Register       |
|--------------|------|----------------|-------------------|------|----------------|
| Dn           | 000  | reg. number.Dn | (xxx).W           | 111  | 000            |
| An           | —    | —              | (xxx).L           | 111  | 001            |
| (An)         | 010  | reg. number.An | # <data>          | —    | —              |
| (An)+        | —    | —              | (d16,PC)          | 111  | 010            |
| –(An)        | —    | —              | (d8,PC,Xn)        | 111  | 011            |
| (d16,An)     | 101  | reg. number.An | (bd,PC,Xn)        | 111  | 011            |
| (d8,An,Xn)   | 110  | reg. number.An | ([bd,PC,Xn],od)   | 111  | 011            |
| (bd,An,Xn)   | 110  | reg. number.An | ([bd,PC],Xn,od)   | 111  | 011            |
| ([bd,An,Xn],od) | 110 | reg. number.An | ([bd,PC],Xn,od)  | 111  | 011            |

---

## Page 273

# BFINS

## Insert Bit Field

### Operation: 
Dn → <bit field> of Destination

### Assembler Syntax: 
BFINS Dn, <ea> {offset:width}

### Attributes: 
Unsized

### Description: 
Move a bit field from the low-order bits of the specified data register to a bit field at the specified effective address location. The condition codes are set according to the inserted value.

The field selection is specified by a field offset and field width. The field offset denotes the starting bit of the field. The field width determines the number of bits to be included in the field.

### Condition Codes: 

| X | N | Z | V | C |
|---|---|---|---|---|
| ‾ | * | 0 | 0 | 0 |

- **N** Set if the most significant bit of the field is set. Cleared otherwise.
- **Z** Set if all bits of the field are zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 1  | 1  | 1  | 1 | 1 |   |   |   |   |   |   |   |   |
| 0  | Register | Do | Offset | Dw | Width | Mode | Register |

### Instruction Fields:

- **Effective Address field** — Specifies the base location for the bit field. Only data register direct or alterable control addressing modes are allowed as shown below:

- **Register field** — Specifies the source data register operand.

- **Do field** — Determines how the field offset is specified.  
  0—the field offset is in the Offset field.  
  1—bits [8:6] of the extension word specify a data register which contains the offset; bits [10:9] are 0.

- **Offset field** — Specifies the field offset, depending on Do.  
  If Do = 0—the Offset field is an immediate operand; the operand value is in the range 0-31, specifying a field offset of 0-31.  
  If Do = 1—the Offset field specifies a data register which contains the offset. The value is in the range −2³¹ to 2³¹ − 1.

---

## Page 274

# BFINS

## Insert Bit Field

**Dw field** — Determines how the field width is specified.
- `0` — the field width is in the Width field.
- `1` — bits `[2:0]` of the extension word specify a data register which contains the width; bits `[4:3]` are 0.

**Width field** — Specifies the field width, depending on Dw.

- If Dw = 0 — the Width field is an immediate operand; the operand value is in the range 0, 1-31, specifying a field width of 32, 1-31.
- If Dw = 1 — the Width field specifies a data register which contains the width. The operand value is taken modulo 32, with values 0, 1-31 specifying a field width of 32, 1-31.

| Addr. Mode        | Mode | Register     |
|-------------------|------|--------------|
| Dn                | 000  | reg. number: Dn |
| An                | —    | —            |
| (An)              | 010  | reg. number: An |
| (An)+             | —    | —            |
| -(An)             | —    | —            |
| (d16,An)          | 101  | reg. number: An |
| (d8,An,Xn)        | 110  | reg. number: An |
| (bd,An,Xn)        | 110  | reg. number: An |
| ([bd,An,Xn],od)   | 110  | reg. number: An |
| ([bd,An],Xn,od)   | 110  | reg. number: An |

| Addr. Mode        | Mode | Register     |
|-------------------|------|--------------|
| (xxx).W           | 111  | 000          |
| (xxx).L           | 111  | 001          |
| #\<data>          | —    | —            |
| (d16,PC)          | —    | —            |
| (d8,PC,Xn)        | —    | —            |
| (bd,PC,Xn)        | —    | —            |
| ([bd,PC,Xn],od)   | —    | —            |
| ([bd,PC],Xn,od)   | —    | —            |

---

## Page 275

# BFSET Set Bit Field

## Operation:
1s → \<bit field\> of Destination

## Assembler Syntax:
BFSET \<ea\> \{offset:width\}

## Attributes:
Unsized

## Description:
Set all bits of a bit field at the specified effective address location. The condition codes are set according to the value in the field before it is set.

The field selection is specified by a field offset and field width. The field offset denotes the starting bit of the field. The field width determines the number of bits to be included in the field.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the most significant bit of the field is set. Cleared otherwise.
- **Z** Set if all bits of the field are zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| 1  | 1  | 1  | 0  | 1  | 1  | 0 | 1 | 1 | Effective Address | Mode | Register |
| 0  | 0  | 0  | 0  | D0 | Offset | Dw | Width |

## Instruction Fields:

- **Effective Address field** — Specifies the base location for the bit field. Only data register direct or alterable control addressing modes are allowed as shown below:

- **D0 field** — Determines how the field offset is specified.
  - 0 — the field offset is in the Offset field.
  - 1 — bits [8:6] of the extension word specify a data register which contains the offset; bits [10:9] are 0.

- **Offset field** — Specifies the field offset, depending on D0.
  - If D0 = 0 — the Offset field is an immediate operand; the operand value is in the range 0-31, specifying a field offset of 0-31.
  - If D0 = 1 — the Offset field specifies a data register which contains the offset. The value is in the range −2^31 to 2^31 − 1.

---

## Page 276

# BFSET

**Set Bit Field**

## Dw field — Determines how the field width is specified.
0—the field width is in the Width field.  
1—bits [2:0] of the extension word specify a data register which contains the width; bits [4:3] are 0.

## Width field — Specifies the field width, depending on Dw.
If Dw = 0—the Width field is an immediate operand; the operand value is in the range 0, 1-31, specifying a field width of 32, 1-31.  
If Dw = 1—the Width field specifies a data register which contains the width. The operand value is taken modulo 32, with values 0, 1-31 specifying a field width of 32, 1-31.

| Addr. Mode    | Mode | Register       | Addr. Mode         | Mode | Register    |
|---------------|------|----------------|--------------------|------|-------------|
| Dn            | 000  | reg. number: Dn| (xxx).W            | 111  | 000         |
| An            | —    | —              | (xxx).L            | 111  | 001         |
| (An)          | 010  | reg. number: An| #<data>            | —    | —           |
| (An)+         | —    | —              | (d16,PC)           | —    | —           |
| -(An)         | —    | —              | (d8,PC,Xn)         | —    | —           |
| (d16,An)      | 101  | reg. number: An| (bd,PC,Xn)         | —    | —           |
| (d8,An,Xn)    | 110  | reg. number: An| ([bd,PC,Xn],od)    | —    | —           |
| (bd,An,Xn)    | 110  | reg. number: An| ([bd,PC],Xn,od)    | —    | —           |
| ([bd,An,Xn],od)| 110 | reg. number: An|                    |      |             |
| ([bd,An],Xn,od)| 110 | reg. number: An|                    |      |             |

---

## Page 277

# BFTST

## Test Bit Field

**Operation:**  
&lt;bit field&gt; of Destination

**Assembler Syntax:**  
BFTST &lt;ea&gt; {offset:width}

**Attributes:**  
Unsized

**Description:**  
Extract a bit field from the specified effective address location, and set the condition codes according to the value in the field.

The field selection is specified by a field offset and field width. The field offset denotes the starting bit of the field. The field width determines the number of bits to be included in the field.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the most significant bit of the field is set. Cleared otherwise.
- **Z** Set if all bits of the field are zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

### Instruction Format:

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0  
1   1   1   0   0  0  0  1   1         Effective Address
Mode     | Register
0   0   0   0    Do    Offset      Dw   Width
```

### Instruction Fields:

- **Effective Address field** — Specifies the base location for the bit field. Only data register direct or control addressing modes are allowed as shown below:

- **Do field** — Determines how the field offset is specified.
  - 0 — the field offset is in the Offset field.
  - 1 — bits [8:6] of the extension word specify a data register which contains the offset; bits [10:9] are 0.

- **Offset field** — Specifies the field offset, depending on Do.
  - If Do = 0 — the Offset field is an immediate operand; the operand value is in the range 0-31, specifying a field offset of 0-31.
  - If Do = 1 — the Offset field specifies a data register which contains the offset. The value is in the range −2^31 to 2^31 − 1.

---

## Page 278

# BFTST

### Test Bit Field

Dw field — Determines how the field width is specified.

0—the field width is in the Width field.

1—bits [2:0] of the extension word specify a data register which contains the width; bits [4:3] are 0.

Width field — Specifies the field width, depending on Dw.

If Dw = 0—the Width field is an immediate operand; the operand value is in the range 0, 1-31, specifying a field width of 32, 1-31.

If Dw = 1—the Width field specifies a data register which contains the width. The operand value is taken modulo 32, with values 0, 1-31 specifying a field width of 32, 1-31.

| Addr. Mode   | Mode          | Register      |
|--------------|---------------|---------------|
| Dn           | 000           | reg. number: Dn |
| An           | —             | —             |
| (An)         | 010           | reg. number: An |
| (An)+        | —             | —             |
| -(An)        | —             | —             |
| (d16, An)    | 101           | reg. number: An |
| (d8, An, Xn) | 110           | reg. number: An |
| (bd, An, Xn) | 110           | reg. number: An |
| ([bd, An, Xn], od) | 110     | reg. number: An |
| ([bd, An], Xn, od) | 110     | reg. number: An |

| Addr. Mode     | Mode      | Register      |
|----------------|-----------|---------------|
| (xxx).W        | 111       | 000           |
| (xxx).L        | 111       | 001           |
| #<data>        | —         | —             |
| (d16, PC)      | 111       | 010           |
| (d8, PC, Xn)   | 111       | 011           |
| (bd, PC, Xn)   | 111       | 011           |
| ([bd, PC, Xn], od) | 111   | 011           |
| ([bd, PC], Xn, od) | 111   | 011           |

---

## Page 279

# BKPT

## Breakpoint

### Operation
If breakpoint vector acknowledged  
then execute returned operation word  
else Trap as Illegal instruction  

### Assembler

**Syntax:** BKPT #\<data\>

**Attributes:** Unsized

### Description
This instruction is used to support the program breakpoint function for debug monitors and real-time hardware emulators, and the operation will be dependent on the implementation. Execution of this instruction will cause the MC68020 to run a breakpoint acknowledge bus cycle, with the immediate data (value 0-7) presented on address lines A2, A3, and A4, and zeros on address lines A0 and A1. Two responses are permitted: normal and exception.

The normal response to the MC68020 is an operation word (typically an instruction, originally replaced by the breakpoint instruction) on the data lines with the DSACKx signal asserted. This operation word will then be executed in place of the breakpoint instruction.

For the exception response, a bus error signal will cause the MC68020 to take an illegal instruction exception.

### Condition Codes
Not affected.

### Instruction Format
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 1 | Vector |

### Instruction Fields
Vector field — Specifies the breakpoint for which the processor is to request the corresponding operation word.

---

## Page 280

# BRA  
Branch Always

## Operation:  
PC + d → PC

## Assembler Syntax:  
BRA <label>

## Attributes:  
Size = (Byte, Word, Long)

## Description:  
Program execution continues at location (PC) + displacement. The displacement is a twos complement integer, which counts the relative distance in bytes. The value in the PC is the instruction location plus two. If the 8-bit displacement in the instruction word is zero, then the 16-bit displacement (word immediately following the instruction) is used. If the 8-bit displacement in the instruction word is all ones ($FF), then the 32-bit displacement (long word immediately following the instruction) is used.

## Condition Codes:  
Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 1  | 0  | 0  | 0  | 0 | 0 | 8-Bit Displacement                                   |
|                                                              | 16-Bit Displacement if 8-Bit Displacement = $00         |
|                                                              | 32-Bit Displacement if 8-Bit Displacement = $FF         |

## Instruction Fields:  
8-Bit Displacement field — Two complement integer specifying the relative distance (in bytes) between the branch instruction and the next instruction to be executed.  
16-Bit Displacement field — Allows a larger displacement than 8 bits. Used only if the 8-bit displacement is equal to $00.  
32-Bit Displacement field — Allows a larger displacement than 8 bits. Used only if the 8-bit displacement is equal to $FF.

## Note:  
A short branch to the immediately following instruction cannot be generated because it would result in a zero offset, which forces a word branch instruction definition.

---

## Page 281

# BSET

## Test a Bit and Set

### Operation:
\[
\sim(<\text{bit number}> \text{ of Destination}) \rightarrow Z; \\
1 \rightarrow <\text{bit number}> \text{ of Destination}
\]

### Assembler
**BSET Dn, <ea>**  
**Syntax:** BSET #<data>,<ea>

### Attributes:
**Size = (Byte, Long)**

### Description:
A bit in the destination operand is tested, and the state of the specified bit is reflected in the Z condition code. After the test, the specified bit is set in the destination. If a data register is the destination, then the bit numbering is modulo 32, allowing bit manipulation on all bits in a data register. If a memory location is the destination, a byte is read from that location, the bit operation performed using the bit number, modulo 8, and the byte written back to the location. Bit zero refers to the least significant bit. The bit number for this operation may be specified in two different ways:

1. **Immediate** — the bit number is specified in a second word of the instruction.
2. **Register** — the bit number is contained in a data register specified in the instruction.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | - | * | - | - |

- **N** Not affected.
- **Z** Set if the bit tested is zero. Cleared otherwise.
- **V** Not affected.
- **C** Not affected.
- **X** Not affected.

### Instruction Format
(Bit Number Dynamic, specified in a register):

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | Register | 1 | 1 | 1 | Effective Address | Mode | Register |

### Instruction Fields
(Bit Number Dynamic):

- **Register field** — Specifies the data register whose content is the bit number.
- **Effective Address field** — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

---

## Page 282

# BSET

## Test a Bit and Set

| Addr. Mode       | Mode | Register      |
|------------------|------|---------------|
| Dn*              | 000  | reg. number:Dn|
| An               | —    | —             |
| (An)             | 010  | reg. number:An|
| (An)+            | 011  | reg. number:An|
| -(An)            | 100  | reg. number:An|
| (d16,An)         | 101  | reg. number:An|
| (d8,An,Xn)       | 110  | reg. number:An|
| (bd,An,Xn)       | 110  | reg. number:An|
| ([bd,An],Xn,od)  | 110  | reg. number:An|
| ([bd,An,Xn],od)  | 110  | reg. number:An|

| Addr. Mode        | Mode | Register      |
|-------------------|------|---------------|
| (xxx).W           | 111  | 000           |
| (xxx).L           | 111  | 001           |
| #<data>           | —    | —             |
| (d16,PC)          | —    | —             |
| (d8,PC,Xn)        | —    | —             |
| (bd,PC,Xn)        | —    | —             |
| ([bd,PC],Xn,od)   | —    | —             |
| ([bd,PC,Xn],od)   | —    | —             |

* Long only; all others are byte only.

## Instruction Format

(Bit Number Static, specified as immediate data):

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 0  | 0 | 0 | 1 | 1 | Mode | Register         |
| 0  | 0  | 0  | 0  | 0  | 0  | 0 | 0 | 0 | 0 | Bit Number          |

## Instruction Fields

(Bit Number Static):

Effective Address field — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

| Addr. Mode       | Mode | Register      |
|------------------|------|---------------|
| Dn*              | 000  | reg. number:Dn|
| An               | —    | —             |
| (An)             | 010  | reg. number:An|
| (An)+            | 011  | reg. number:An|
| -(An)            | 100  | reg. number:An|
| (d16,An)         | 101  | reg. number:An|
| (d8,An,Xn)       | 110  | reg. number:An|
| (bd,An,Xn)       | 110  | reg. number:An|
| ([bd,An],Xn,od)  | 110  | reg. number:An|
| ([bd,An,Xn],od)  | 110  | reg. number:An|

| Addr. Mode        | Mode | Register      |
|-------------------|------|---------------|
| (xxx).W           | 111  | 000           |
| (xxx).L           | 111  | 001           |
| #<data>           | —    | —             |
| (d16,PC)          | —    | —             |
| (d8,PC,Xn)        | —    | —             |
| (bd,PC,Xn)        | —    | —             |
| ([bd,PC],Xn,od)   | —    | —             |
| ([bd,PC,Xn],od)   | —    | —             |

* Long only; all others are byte only.

Bit Number field — Specifies bit numbers.

---

## Page 283

# BSR - Branch to Subroutine

## Operation
SP - 4 → SP; PC → (SP); PC + d → PC

## Assembler Syntax
BSR `<label>`

## Attributes
Size = (Byte, Word, Long)

## Description
The long word address of the instruction immediately following the BSR instruction is pushed onto the system stack. Program execution then continues at location (PC) + displacement. The displacement in a twos complement integer which counts the relative distances in the bytes. The value in the PC is the instruction location plus two. If the 8-bit displacement in the instruction word is zero, then the 16-bit displacement (word immediately following the instruction) is used. If the 8-bit displacement in the instruction word is all ones ($FF), then the 32-bit displacement (long word immediately following the instruction) is used.

## Condition Codes
Not affected.

## Instruction Format

| 15  | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0    |
|-----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|------|
| 0   | 1  | 1  | 0  | 0  | 0  | 0  | 1  | 8-Bit Displacement                   |

- 16-Bit Displacement if 8-Bit Displacement = $00
- 32-Bit Displacement if 8-Bit Displacement = $FF

## Instruction Fields

**8-Bit Displacement field** — Twos complement integer specifying the relative distance (in bytes) between the branch instruction and the next instruction to be executed.

**16-Bit Displacement field** — Allows a larger displacement than 8 bits. Used only if the 8-bit displacement is equal to $00.

**32-Bit Displacement field** — Allows a larger displacement than 8 bits. Used only if the 8-bit displacement is equal to $FF.

## Note
A short subroutine branch to the immediately following instruction cannot be generated because it would result in a zero offset, which forces a word branch instruction definition.

---

## Page 284

# BTST

## Test a Bit

### Operation:
~(<bit number> of Destination)→Z;

### Assembler
BTST Dn,<ea>  
**Syntax:** BTST #<data>,<ea>

### Attributes:
Size = (Byte, Long)

### Description:
A bit in the destination operand is tested, and the state of the specified bit is reflected in the Z condition code. If a data register is the destination, then the bit numbering is modulo 32, allowing bit manipulation on all bits in a data register. If a memory location is the destination, a byte is read from that location, and the bit operation performed using the bit number, modulo 8, with zero referring to the least significant bit. The bit number for this operation may be specified in two different ways:
1. Immediate — the bit number is specified in a second word of the instruction.
2. Register — the bit number is contained in a data register specified in the instruction.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| — | — | * | — | — |

- **N** Not affected.
- **Z** Set if the bit tested is zero. Cleared otherwise.
- **V** Not affected.
- **C** Not affected.
- **X** Not affected.

### Instruction Format (Bit Number Dynamic, specified in a register):

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | Register Dn | 1 | 0 | 0 | Effective Address Mode | Register |

### Instruction Fields (Bit Number Dynamic):
- **Register field** — Specifies the data register whose content is the bit number.
- **Effective Address field** — Specifies the destination location. Only data addressing modes are allowed as shown.

---

## Page 285

# BTST

## Test a Bit

### Addressing Modes

| Addr. Mode       | Mode | Register      |
|------------------|------|---------------|
| Dn*              | 000  | reg. number:Dn|
| An               | —    | —             |
| (An)             | 010  | reg. number:An|
| (An) +           | 011  | reg. number:An|
| -(An)            | 100  | reg. number:An|
| (d16,An)         | 101  | reg. number:An|
| (dg,An,Xn)       | 110  | reg. number:An|
| (bd,An,Xn)       | 110  | reg. number:An|
| ([bd,An,Xn],od)  | 110  | reg. number:An|
| ([bd,An],Xn,od)  | 110  | reg. number:An|

*Long only; all others are byte only.

| Addr. Mode       | Mode | Register      |
|------------------|------|---------------|
| (xxx).W          | 111  | 000           |
| (xxx).L          | 111  | 001           |
| \# < data >      | —    | —             |
| (d16,PC)         | 111  | 010           |
| (dg,PC,Xn)       | 111  | 011           |
| (bd,PC,Xn)       | 111  | 011           |
| ([bd,PC,Xn],od)  | 111  | 011           |
| ([bd,PC],Xn,od)  | 111  | 011           |

### Instruction Format (Bit Number Static, specified as immediate data):

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
0   0   0   0   1  0  0  0  1  1  Effective Address
0   0   0  0  0   0   Mode  |  Register
0   0   0  0  Bit Number
```

### Instruction Fields (Bit Number Static):

Effective Address field — Specifies the destination location. Only data addressing modes are allowed as shown:

| Addr. Mode       | Mode | Register      |
|------------------|------|---------------|
| Dn*              | 000  | reg. number:Dn|
| An               | —    | —             |
| (An)             | 010  | reg. number:An|
| (An) +           | 011  | reg. number:An|
| -(An)            | 100  | reg. number:An|
| (d16,An)         | 101  | reg. number:An|
| (dg,An,Xn)       | 110  | reg. number:An|
| (bd,An,Xn)       | 110  | reg. number:An|
| ([bd,An,Xn],od)  | 110  | reg. number:An|
| ([bd,An],Xn,od)  | 110  | reg. number:An|

*Long only; all others are byte only.

Bit Number field — Specifies bit numbers.

---

## Page 286

# CALLM

## CALL Module

### Operation:
Save current module state on stack;  
Load new module state from destination

### Assembler
**Syntax:** CALLM #<data>,<ea>

**Attributes:** Unsized

### Description:
The effective address of the instruction is the location of an external module descriptor. A module frame is created on the top of the stack, and the current module state is saved in the frame. The immediate operand specifies the number of bytes of arguments to be passed to the called module. A new module state is loaded from the descriptor addressed by the effective address. Additional information is presented in Appendix D.

### Condition Codes:
Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 1  | 1 | 0 | 1 | 1 | Effective Address |
| 0  | 0  | 0  | 0  | 0  | 0  | Mode | Register |
| 0  | 0  | 0  | 0  | 0  | 0  | Argument Count |

### Instruction Fields:
Effective Address field — Specifies the address of the module descriptor. Only control addressing modes are allowed as shown:

| Addr. Mode | Mode | Register       | Addr. Mode   | Mode | Register      |
|------------|------|----------------|--------------|------|---------------|
| Dn         | —    | —              | (xxx).W      | 111  | 000           |
| An         | —    | —              | (xxx).L      | 111  | 001           |
| (An)       | 010  | reg. number:An | #<data>      | —    | —             |
| (An)+      | —    | —              | (d16,PC)     | 111  | 010           |
| -(An)      | —    | —              | (d8,PC,Xn)   | 111  | 011           |
| (d16,An)   | 101  | reg. number:An | (bd,PC,Xn)   | 111  | 011           |
| (d8,An,Xn) | 110  | reg. number:An | ([bd,PC,Xn],od) | 111  | 011       |
| (bd,An,Xn) | 110  | reg. number:An | ([bd,PC],Xn,od) | 111  | 011        |
| ([bd,An,Xn],od) | 110 | reg. number:An |

**Argument Count field** — Specifies the number of bytes of arguments to be passed to the called module. The 8-bit field can specify from 0 to 255 bytes of arguments. The same number of bytes is removed from the stack by the RTM instruction.

---

## Page 287

# CAS CAS2  
## Compare and Swap with Operand

**Operation:**  
Destination – Compare Operand→cc;  
if Z, Update_Operand→Destination  
else Destination→Compare_Operand

**Assembler**: CAS Dc,Du,<ea>  
**Syntax**: CAS2 Dc1:Dc2,Du1:Du2,{Rn1}:{Rn2}  

**Attributes:**  
Size = (Byte, Word, Long)

**Description:**  
The Effective Address operand(s) is fetched and compared to the compare operand data register(s). If the operands match, the update operand data register(s) is (are) written to the destination location(s); otherwise, the memory operand location is left unchanged and the compare operand is loaded with the memory operand. The operation is indivisible (using a read-modify-write memory cycle) to allow synchronization of several processors. Additional information is presented in Appendix D.

**Condition Codes:**

| x | N | x | V | C |
|---|---|---|---|---|
| - | * | * | * | * |

N - Set if the result is negative. Cleared otherwise.  
Z - Set if the result is zero. Cleared otherwise.  
V - Set if an overflow is generated. Cleared otherwise.  
C - Set if a carry is generated. Cleared otherwise.  
X - Not affected.

## Instruction Format: (Single Operand)

```
15 | 14  | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0
---|-----|----|----|----|----|----|----|---|---|---|---|---|---|---|---
 0 | 0   | 0  | 1  | Size | 0  | 1  | 1  | Mode  |  Effective Address   
 0 | 0   | 0  | 0  | 0   | 0  | Du | 0  | 0 | Dc |  Register
```

**Instruction Fields:**

- **Size field** — Specifies the size of the operation.  
  01—byte operation.  
  10—word operation.  
  11—long operation.

- **Effective Address field** — Specifies the location of the tested operand. Only alterable memory addressing modes are allowed as shown below:

- **Du field** — Specifies the data register which holds the update value to be written to the memory operand location if the comparison is successful.

- **Dc field** — Specifies the data register which contains the test value to be compared against the memory operand.

---

## Page 288

# CAS CAS2

## Compare and Swap with Operand

### Addressing Modes

| Addr. Mode  | Mode       | Register      | Addr. Mode    | Mode       | Register  |
|-------------|------------|---------------|---------------|------------|-----------|
| Dn          | -          | -             | (xxx).W       | 111        | 000       |
| An          | -          | -             | (xxx).L       | 111        | 001       |
| (An)        | 010        | reg. number:An| # < data >    | -          | -         |
| (An) +      | 011        | reg. number:An| (d16,PC)      | -          | -         |
| -(An)       | 100        | reg. number:An| (d8,PC,Xn)    | -          | -         |
| (d16,An)    | 101        | reg. number:An| (bd,PC,Xn)    | -          | -         |
| (bd,An,Xn)  | 110        | reg. number:An| ([bd,PC,Xn],od)| -         | -         |
| ([bd,An,Xn],od) | 110    | reg. number:An| ([bd,PC],Xn,od)| -         | -         |

### Instruction Format (Dual Operand)

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
0   0   0   0   1   Size  0  1  1  1  1  1  1  0  0
D/A1   Rn1  0  0  0  Du1  0  0  0  Dc1
D/A2   Rn2  0  0  0  Du2  0  0  0  Dc2
```

### Instruction Fields

- **Size field** — Specifies the size of the operation.
  - 01—byte operation.
  - 10—word operation.
  - 11—long operation.
- **D/A1, D/A2 field** — Specify whether Rn1 and Rn2 reference data or address registers, respectively.
  - 0—The corresponding register is a data register.
  - 1—The corresponding register is an address register.
- **Rn1, Rn2 field** — Specify the numbers of the registers which contain the address of the first and second tested operands, respectively. If the operands overlap in memory, the results of any memory update are undefined.
- **Du1, Du2 field** — Specify the data registers which hold the update values to be written to the first and second memory operand locations if the comparison is successful.
- **Dc1, Dc2 field** — Specify the data registers which contain the test values to be compared against the first and second memory operands, respectively. If Dc1 and Dc2 specify the same data register and the comparison fails, the data register is loaded from the first memory operand.

### Programming Note

The CAS and CAS2 instructions may be used to perform secure update operations on system control data structures in a multi-processing environment.

B-55

---

## Page 289

# CHK

## Check Register Against Bounds

### Operation

If Dn < 0 or Dn > Source then TRAP

### Assembler Syntax

CHK `<ea>`,Dn

### Attributes

Size = (Word, Long)

### Description

The content of the data register specified in the instruction is examined and compared to the upper bound. The upper bound is a twos complement integer. If the register value is less than zero or greater than the upper bound, then the processor initiates exception processing. The vector number is generated to reference the CHK instruction exception vector.

### Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
|   | * | U | U | U |

- **N** Set if Dn < 0; cleared if Dn > Source. Undefined otherwise.
- **Z** Undefined.
- **V** Undefined.
- **C** Undefined.
- **X** Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | Register Dn | Size | Effective Address Mode | Register |

### Instruction Fields

- **Register field** — Specifies the data register whose content is checked.
- **Size field** — Specifies the size of the operation.
  - 110—word operation.
  - 100—long operation.
- **Effective Address field** — Specifies the upper bound operand word. Only data addressing modes are allowed as shown:

B-56

---

## Page 290

# CHK

## Check Register Against Bounds

| Addr. Mode       | Mode | Register       |
|------------------|------|----------------|
| Dn *             | 000  | reg. number: Dn|
| An               | —    | —              |
| (An)             | 010  | reg. number: An|
| (An) +           | 011  | reg. number: An|
| – (An)           | 100  | reg. number: An|
| (d16, An)        | 101  | reg. number: An|
| (d8, An, Xn)     | 110  | reg. number: An|
| (bd, An, Xn)     | 110  | reg. number: An|
| ([bd, An, Xn], od)| 110 | reg. number: An|
| ([bd, An], Xn, od)| 110 | reg. number: An|

| Addr. Mode      | Mode | Register        |
|-----------------|------|-----------------|
| (xxx).W         | 111  | 000             |
| (xxx).L         | 111  | 001             |
| # <data>        | 111  | 100             |
| (d16, PC)       | 111  | 010             |
| (d8, PC, Xn)    | 111  | 011             |
| (bd, PC, Xn)    | 111  | 011             |
| ([bd, PC, Xn], od) | 111 | 011          |
| ([bd, PC], Xn, od) | 111 | 011          |

---

## Page 291

# CHK2

## Check Register Against Bounds

### Operation: 

If Rn < Source — lower-bound or  
Rn > Source — upper-bound  
Then TRAP

### Assembler Syntax: 

CHK2 `<ea>`, Rn

### Attributes: 

Size = (Byte, Word, Long)

### Description: 

Check the value in Rn against the bounds pair at the effective address location. The lower bound is at the address specified by the effective address, with the upper bound at that address plus the operand length. For signed comparisons, the arithmetically smaller value should be the lower bound, while for unsigned comparison, the logically smaller value should be the lower bound.

The size of the data to be checked, and the bounds to be used, may be specified as byte, word, or long. If the checked register is a data register and the operation size is byte or word, only the appropriate low-order part of Rn is checked. If the checked register is an address register and the operation size is byte or word, the bounds operands are sign-extended to 32 bits and the resultant operands compared against the full 32 bits of An.

If the upper bound equals the lower bound, then the valid range is a single value. If the register operand is out of bounds, the processor initiates exception processing. The vector number is generated to reference the CHK instruction exception vector. Otherwise, the next instruction is executed.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
|   | U | * | U | * |

- **N** Undefined.
- **Z** Set if Rn is equal to either bound. Cleared otherwise.
- **V** Undefined.
- **C** Set if Rn is out of bounds. Cleared otherwise.
- **X** Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | Size | 0 | 1 | 1 | Effective Address |
| D/A Register | 1 | 0 | 0 | 0 | 0 | 0 | 0 | Mode | Register |   |   |

B-58

---

## Page 292

# CHK2

## Check Register Against Bounds

### Instruction Fields:

Size field — Specifies the size of the operation.
- 00—byte operation.
- 01—word operation.
- 10—long operation.

Effective Address field — Specifies the location of the bounds operands. Only control addressing modes are allowed as shown below:
D/A field — Specifies whether an address register or data register is to be checked.
- 0—Data register.
- 1—Address register.

Register field — Specifies the address or data register whose content is to be checked.

| Addr. Mode        | Mode | Register     |
|-------------------|------|--------------|
| Dn                |      |              |
| An                |      |              |
| (An)              | 010  | reg. number:An |
| (An)+             |      |              |
| -(An)             |      |              |
| (d16,An)          | 101  | reg. number:An |
| (d8,An,Xn)        | 110  | reg. number:An |
| (bd,An,Xn)        | 110  | reg. number:An |
| ([bd,An,Xn],od)   | 110  | reg. number:An |
| ([bd,An],Xn,od)   | 110  | reg. number:An |

| Addr. Mode        | Mode | Register     |
|-------------------|------|--------------|
| (xxx).W           | 111  | 000          |
| (xxx).L           | 111  | 001          |
| #<data>           |      |              |
| (d16,PC)          | 111  | 010          |
| (d8,PC,Xn)        | 111  | 011          |
| (bd,PC,Xn)        | 111  | 011          |
| ([bd,PC,Xn],od)   | 111  | 011          |
| ([bd,PC],Xn,od)   | 111  | 011          |

---

## Page 293

# CLR

## Clear an Operand

### Operation:
0 → Destination

### Assembler Syntax:
CLR `<ea>`

### Attributes:
Size = (Byte, Word, Long)

### Description:
The destination is cleared to all zero. The size of the operation may be specified to be byte, word, or long.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | 0 | 1 | 0 | 0 |

- **N** Always cleared.
- **Z** Always set.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

### Instruction Format:
```
 15  14   13  12  11  10  9 8  7 6  5 4  3 2  1 0
| 0 | 1 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | Size | Mode | Register |
```

### Instruction Fields:
- **Size field** — Specifies the size of the operation.
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
- **Effective Address field** — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

| Addr. Mode    | Mode | Register     | Addr. Mode       | Mode | Register      |
|---------------|------|--------------|------------------|------|---------------|
| Dn*           | 000  | reg. number: Dn | (xxx).W        | 111  | 000           |
| An            | —    | —            | (xxx).L         | 111  | 001           |
| (An)          | 010  | reg. number: An | #<data>       | —    | —             |
| (An)+         | 011  | reg. number: An | (d16, PC)     | —    | —             |
| -(An)         | 100  | reg. number: An | (d8, PC, Xn)  | —    | —             |
| (d16, An)     | 101  | reg. number: An | (bd, PC, Xn)  | —    | —             |
| (d8, An, Xn)  | 110  | reg. number: An | ([bd, PC, Xn],od) | —  | —            |
| (bd, An, Xn)  | 110  | reg. number: An | ([bd, PC, Xn],od) | — | —            |
| ([bd, An, Xn],od) | 110 | reg. number: An |               |      |               |
| ([bd, An, Xn],od) | 110 | reg. number: An |               |      |               |

B-60

---

## Page 294

# CMP

**Compare**

## Operation
Destination — Source

## Assembler Syntax
CMP `<ea>`,Dn

## Attributes
Size = (Byte, Word, Long)

## Description
Subtract the source operand from the specified data register and set the condition codes according to the result; the data register is not changed. The size of the operation may be byte, word, or long.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
|   | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a borrow is generated. Cleared otherwise.
- **X** Not affected.

## Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 1  | 1  | Register Dn | Op-Mode  | Effective Address Mode | Register |

## Instruction Fields

- **Register field** — Specifies the destination data register.
- **Op-Mode field** —

  | Byte | Word | Long | Operation   |
  |------|------|------|-------------|
  | 000  | 001  | 010  | Dn—(`<ea>`) |

- **Effective Address field** — Specifies the source operand. All addressing modes are allowed as shown:

---

## Page 295

# CMP

## Compare

| Addr. Mode          | Mode           | Register         |
|---------------------|----------------|------------------|
| Dn                  | 000            | reg. number:Dn   |
| An*                 | 001            | reg. number:An   |
| (An)                | 010            | reg. number:An   |
| (An)+               | 011            | reg. number:An   |
| -(An)               | 100            | reg. number:An   |
| (d16,An)            | 101            | reg. number:An   |
| (dg,An,Xn)          | 110            | reg. number:An   |
| (bd,An,Xn)          | 110            | reg. number:An   |
| ([bd,An,Xn],od)     | 110            | reg. number:An   |
| ([bd,An],Xn,od)     | 110            | reg. number:An   |

| Addr. Mode          | Mode           | Register         |
|---------------------|----------------|------------------|
| (xxx).W             | 111            | 000              |
| (xxx).L             | 111            | 001              |
| #<data>             | 111            | 100              |
| (d16,PC)            | 111            | 010              |
| (dg,PC,Xn)          | 111            | 011              |
| (bd,PC,Xn)          | 111            | 011              |
| ([bd,PC,Xn],od)     | 111            | 011              |
| ([bd,PC],Xn,od)     | 111            | 011              |

*Word and Long only.

Note: CMPA is used when the destination is an address register. CMPI is used when the source is immediate data. CMPM is used for memory to memory compares. Most assemblers automatically make this distinction.

---

## Page 296

# CMPA Compare Address CMPA

**Operation:**  
Destination – Source

**Assembler Syntax:**  
CMPA `<ea>`,An

**Attributes:**  
Size = (Word, Long)

**Description:**  
Subtract the source operand from the destination address register and set the condition codes according to the result; the address register is not changed. The size of the operation may be specified to be word or long. Word length source operands are sign extended to 32-bit quantities before the operation is done.

**Condition Codes:**

|   | N | Z | V | C |
|---|---|---|---|---|
|   | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a borrow is generated. Cleared otherwise.
- **X** Not affected.

**Instruction Format:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 1  | 1 | Register An | Op-Mode | Effective Address Mode | Register |

**Instruction Fields:**

- **Register field** — Specifies the destination data register.
- **Op-Mode field** — Specifies the size of the operation:
  - 011—word operation. The source operand is sign-extended to a long operand and the operation is performed on the address register using all 32 bits.
  - 111—long operation.
- **Effective Address field** — Specifies the source operand. All addressing modes are allowed as shown:

---

## Page 297

# CMPA
## Compare Address

| Addr. Mode       | Mode | Register       |
|------------------|------|----------------|
| Dn               | 000  | reg. number:Dn |
| An               | 001  | reg. number:An |
| (An)             | 010  | reg. number:An |
| (An) +           | 011  | reg. number:An |
| -(An)            | 100  | reg. number:An |
| (d16,An)         | 101  | reg. number:An |
| (d8,An,Xn)       | 110  | reg. number:An |
| (bd,An,Xn)       | 110  | reg. number:An |
| ([bd,An,Xn],od)  | 110  | reg. number:An |
| ([bd,An],Xn,od)  | 110  | reg. number:An |

| Addr. Mode       | Mode | Register       |
|------------------|------|----------------|
| (xxx).W          | 111  | 000            |
| (xxx).L          | 111  | 001            |
| #<data>          | 111  | 100            |
| (d16,PC)         | 111  | 010            |
| (d8,PC,Xn)       | 111  | 011            |
| (bd,PC,Xn)       | 111  | 011            |
| ([bd,PC,Xn],od)  | 111  | 011            |
| ([bd,PC],Xn,od)  | 111  | 011            |

B-64

---

## Page 298

# CMPI

## Compare Immediate

**Operation:** Destination – Immediate Data

**Assembler Syntax:** CMPI #\<data\>,\<ea\>

**Attributes:** Size = (Byte, Word, Long)

**Description:** Subtract the immediate data from the destination operand and set the condition codes according to the result; the destination location is not changed. The size of the operation may be specified to be byte, word, or long. The size of the immediate data matches the operation size.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
|   | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a borrow is generated. Cleared otherwise.
- **X** Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 1  | 1  | 0  | 0 | Size | Mode | Register |

Word Data

Byte Data

Long Data

## Instruction Fields:

- **Size field** — Specifies the size of the operation:
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
  
- **Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown.

---

## Page 299

# CMPI

## Compare Immediate

| Addr. Mode    | Mode   | Register         |  | Addr. Mode    | Mode   | Register         |
|---------------|--------|------------------|--|---------------|--------|------------------|
| Dn            | 000    | reg. number:Dn   |  | (xxx).W       | 111    | 000              |
| An            | —      | —                |  | (xxx).L       | 111    | 001              |
| (An)          | 010    | reg. number:An   |  | #<data>       | —      | —                |
| (An)+         | 011    | reg. number:An   |  | (d16,PC)      | —      | —                |
| -(An)         | 100    | reg. number:An   |  | (d8,PC,Xn)    | —      | —                |
| (d16,An)      | 101    | reg. number:An   |  | (bd,PC,Xn)    | —      | —                |
| (d8,An,Xn)    | 110    | reg. number:An   |  | ([bd,PC,Xn],od) | —    | —                |
| (bd,An,Xn)    | 110    | reg. number:An   |  | ([bd,PC],Xn,od)| —     | —                |
| ([bd,An,Xn],od)| 110   | reg. number:An   |  | —             | —      | —                |
| ([bd,An],Xn,od)| 110   | reg. number:An   |  | —             | —      | —                |

Immediate field — (Data immediately following the instruction):
- If size = 00, then the data is the low order byte of the immediate word.
- If size = 01, then the data is the entire immediate word.
- If size = 10, then the data is the next two immediate words.

---

## Page 300

# CMPM  
Compare Memory  

## Operation:  
Destination – Source  

## Assembler Syntax:  
CMPM (Ay) + ,(Ax) +  

## Attributes:  
Size = (Byte, Word, Long)  

## Description:  
Subtract the source operand from the destination operand, and set the condition codes according to the results; the destination location is not changed. The operands are always addressed with the postincrement addressing mode, using the address registers specified in the instruction. The size of the operation may be specified to be byte, word, or long.  

## Condition Codes:  

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.  
- **Z** Set if the result is zero. Cleared otherwise.  
- **V** Set if an overflow is generated. Cleared otherwise.  
- **C** Set if a borrow is generated. Cleared otherwise.  
- **X** Not affected.  

## Instruction Format:  

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 1  | 1  | Register Ax | 1 | Size | 0 | 0 | 1 | Register Ay |

## Instruction Fields:  
Register Ax field — (always the destination) Specifies an address register for the postincrement addressing mode.  
Size field — Specifies the size of the operation:  
00—byte operation.  
01—word operation.  
10—long operation.  
Register Ay field — (always the source) Specifies an address register for the postincrement addressing mode.

---

## Page 301

# CMP2

**Compare Register Against Bounds**

### Operation:
Compare Rn < Source — lower-bound or  
Rn > Source — upper-bound  
and Set Condition Codes

### Assembler Syntax:
CMP2 `<ea>`,Rn

### Attributes:
Size = (Byte, Word, Long)

### Description:
Compare the value in Rn against the bounds pair at the effective address location and set the condition codes accordingly. The lower bound is at the address specified by the effective address, with the upper bound at that address plus the operand length. For signed comparisons, the arithmetically smaller value should be the lower bound, while for unsigned comparison, the logically smaller value should be the lower bound.

The size of the data to be compared, and the bounds to be used, may be specified as byte, word, or long. If the compared register is a data register and the operation size is byte or word, only the appropriate low-order part of Dn is checked. If the checked register is an address register and the operation size is byte or word, the bounds operands are sign-extended to 32 bits and the resultant operands compared against the full 32 bits of An.

If the upper bound equals the lower bound, then the valid range is a single value.

**NOTE:** This instruction is analogous to CHK2, but avoids causing exception processing to handle the out-of-bounds case.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| — | | * | | * |

- **N** Undefined.
- **Z** Set if Rn is equal to either bound. Cleared otherwise.
- **V** Undefined.
- **C** Set if Rn is out of bounds. Cleared otherwise.
- **X** Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | Size | 0 | 1 | 1 | Mode | Register |
| D/A | Register | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

B-68

---

## Page 302

# CMP2

## Compare Register Against Bounds

### Instruction Fields:

Size field — Specifies the size of the operation.
- 00—byte operation.
- 01—word operation.
- 10—long operation.

Effective Address field — Specifies the location of the bounds pair. Only control memory addressing modes are allowed as shown:

| Addr. Mode   | Mode | Register         | Addr. Mode   | Mode | Register   |
|--------------|------|------------------|--------------|------|------------|
| Dn           | —    | —                | (xxx).W      | 111  | 000        |
| An           | —    | —                | (xxx).L      | 111  | 001        |
| (An)         | 010  | reg. number:An   | #<data>      | —    | —          |
| (An)+        | —    | —                |              |      |            |
| –(An)        | —    | —                |              |      |            |
| (d16,An)     | 101  | reg. number:An   | (d16,PC)     | 111  | 010        |
| (d8,An,Xn)   | 110  | reg. number:An   | (d8,PC,Xn)   | 111  | 011        |
| (bd,An,Xn)   | 110  | reg. number:An   | (bd,PC,Xn)   | 111  | 011        |
| ([bd,An],Xn,od)     | 110  | reg. number:An   | ([bd,PC,Xn],od) | 111  | 011 |

D/A field — Specifies whether an address register or data register is to be compared.
- 0—Data register.
- 1—Address register.

Register field — Specifies the address or data register whose content is to be checked.

---

## Page 303

# cpBcc

## Coprocessor Branch Conditionally

### Operation
If cpcc true then PC + d → PC

### Assembler Syntax
`cpBcc <label>`

### Attributes
Size = (Word, Long)

### Description
If the specified coprocessor condition is met, program execution continues at location (PC) + displacement. The displacement is a twos complement integer which counts the relative distance in bytes. The value in the PC is the address of the displacement word(s). The displacement may be either 16 bits or 32 bits. The coprocessor determines the specific condition from the condition field in the operation word.

### Condition Codes
Not affected.

### Instruction Format
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  |Cp-Id| 0 | 1 | W/L | Coprocessor Condition |

Optional Coprocessor Defined Extension Words  
Word or Long Word Displacement

### Instruction Fields
- **Cp-Id field** — Identifies the coprocessor that is to process this operation.
- **W/L field** — Specifies the size of the displacement.
  - 0 — the displacement is 16 bits.
  - 1 — the displacement is 32 bits.
- **Coprocessor Condition field** — Specifies the coprocessor condition to be tested. This field is passed to the coprocessor, which provides directives to the main processor for processing this instruction.
- **16-Bit Displacement field** — The shortest displacement form for coprocessor branches is 16 bits.
- **32-Bit Displacement field** — Allows a displacement larger than 16 bits.

---

## Page 304

# cpDBcc

## Test Coprocessor Condition and Count

### Operation:
If cpcc false then (Dn - 1 → Dn;  
If Dn ≠ -1 then PC + d → PC)

### Assembler Syntax:
cpDBcc Dn, \<label\>

### Attributes:
Size = (Word)

### Description:
If the specified coprocessor condition is met, execution continues with the next instruction. Otherwise, the low order word in the specified data register is decremented by one. If the result is equal to -1, execution continues with the next instruction. If the result is not equal to -1, execution continues at the location indicated by the current value of PC plus the sign extended 16-bit displacement. The value in the PC is the address of the displacement word. The coprocessor determines the specific condition from the condition word which follows the operation word.

### Condition Codes:
Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1 | 1 | 1 | 1 | Cp-Id | 0 | 0 | 1 | 0 | 0 | 1 | Register |
| 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | Coprocessor Condition |
| Optional Coprocessor Defined Extension Words |
| Displacement |

### Instruction Fields:
Cp-Id field — Identifies the coprocessor that is to process this operation.  
Register field — Specifies the data register which is the counter.  
Coprocessor Condition field — Specifies the coprocessor condition to be tested.
This field is passed to the coprocessor, which provides directives to the main processor for processing this instruction.  
Displacement field — Specifies the distance of the branch (in bytes).

---

## Page 305

# cpGEN

## Coprocessor General Function

### Operation: 
Pass Command Word to Coprocessor

### Assembler Syntax: 
cpGEN \<parameters as defined by coprocessor\>

### Attributes: 
Unsized

### Description: 
This instruction is the form used by coprocessors to specify the general data processing and movement operations. The coprocessor determines the specific operation from the command word which follows the operation word. Usually a coprocessor defines specific instances of this instruction to provide its instruction set.

### Condition Codes: 
May be modified by coprocessor. Unchanged otherwise.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1 | 1 | 1 | 1 | Cp-Id | 0 | 0 | 0 | Effective Address Mode | Register |

Coprocessor Command  
Optional Effective Address or Coprocessor Defined Extension Words

### Instruction Fields:

- **Cp-Id field** — Identifies the coprocessor that is to process this operation.
- **Effective Address field** — Specifies the location of any operand outside the coprocessor. The allowable addressing modes are determined by the operation to be performed.
- **Coprocessor Command field** — Specifies the coprocessor operation to be performed. This word is passed to the coprocessor, which provides directives to the main processor for processing this instruction.

---

## Page 306

# cpRESTORE Coprocessor Restore Functions cpRESTORE
(Privileged Instruction)

## Operation
Restore Internal State of Coprocessor

## Assembler Syntax
cpRESTORE `<ea>`

## Attributes
Unsized

## Description
This instruction is used to restore the internal state of a coprocessor.

## Condition Codes
Not affected.

## Instruction Format
```
15  14  13  12   11  10  9  8  7  6  5  4  3  2  1  0
| 1  |  1 | 1 | Cp-Id | 1 | 0 | 1 |    Effective Address   |
                                    | Mode | Register |
```

## Instruction Field
Cp-Id field — Identifies the coprocessor that is to be restored.  
Effective Address field — Specifies the location where the internal state of the coprocessor is located. Only postincrement or control addressing modes are allowed as shown:

| Addr. Mode     | Mode | Register        | Addr. Mode        | Mode | Register      |
|----------------|------|-----------------|-------------------|------|---------------|
| Dn             |      |                 | (xxx).W           | 111  | 000           |
| An             |      |                 | (xxx).L           | 111  | 001           |
| (An)           | 010  | reg. number:An  | # `<data>`        |      |               |
| (An)+          | 011  | reg. number:An  |                   |      |               |
| -(An)          |      |                 | (d16,PC)          |      |               |
| (d16,An)       |      | reg. number:An  | (dg,PC,Xn)        |      |               |
| (da,An,Xn)     | 110  | reg. number:An  | (bd,PC,Xn)        |      |               |
| (bd,An,Xn)     | 110  | reg. number:An  | ([bd,PC,Xn],od)   |      |               |
| ([bd,An,Xn],od)| 110  | reg. number:An  | ([tbd,PC],Xn,od)  |      |               |

## Programmer's Note
If the format word returned by the coprocessor indicates “come again”, pending interrupts are not serviced.

---

## Page 307

# cpSAVE

## Coprocessor Save Function  
(Privileged Instruction)

### Operation: 
Save Internal State of Coprocessor

### Assembler Syntax:
`cpSAVE <ea>`

### Attributes:
Unsized

### Description:
This instruction is used to save the internal state of a coprocessor.

### Condition Codes:
Not affected.

### Instruction Format:
| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 1  | 0 | 0 | **Effective Address Mode** | **Register** |

### Instruction Fields:
- **Cp-Id field** — Identifies the coprocessor that is to save its state.
- **Effective Address field** — Specifies the location where the internal state of the coprocessor is to be saved. Only predecrement or alterable control addressing modes are allowed as shown:

| Addr. Mode  | Mode | Register      |
|-------------|------|---------------|
| Dn          |      |               |
| An          |      |               |
| (An)        | 010  | reg. number:An|
| (An)+       |      |               |
| -(An)       | 100  | reg. number:An|
| (d16,An)    | 101  | reg. number:An|
| (d8,An,Xn)  | 110  | reg. number:An|
| (bd,An,Xn)  | 110  | reg. number:An|
| ([bd,An,Xn],od) | 110  | reg. number:An|
| ([bd,An],Xn,od) | 110  | reg. number:An|

| Addr. Mode  | Mode | Register        |
|-------------|------|-----------------|
| (xxx).W     | 111  | 000             |
| (xxx).L     | 111  | 001             |
| #<data>     |      |                 |
| (d16,PC)    |      |                 |
| (d8,PC,Xn)  |      |                 |
| (bd,PC,Xn)  |      |                 |
| ([bd,PC,Xn],od) |  |                 |
| ([bd,PC],Xn,od) |  |                 |

---

## Page 308

# cpScc

Coprocessor Set According to Condition

## Operation:

If cpcc true then 1s → Destination  
else 0s → Destination

## Assembler

**Syntax:**  
cpScc `<ea>`

**Attributes:**  
Size = (Byte)

**Description:**  
The specified coprocessor condition code is tested; if the condition is true, the byte specified by the effective address is set to TRUE (all ones), otherwise that byte is set to FALSE (all zeros). The coprocessor determines the specific condition from the condition word which follows the operation word.

**Condition Codes:**  
Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0  | 0  | 1  | Effective Address Mode | Register |
| 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | Coprocessor Condition |

Optional Effective Address or Coprocessor Defined Extension Words

## Instruction Fields:

Cp-Id field — Identifies the coprocessor that is to process this operation.  
Effective Address field — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

| Addr. Mode | Mode | Register        | Addr. Mode  | Mode | Register        |
|------------|------|-----------------|-------------|------|-----------------|
| Dn         | 000  | reg. number: Dn | (xxx).W     | 111  | 000             |
| An         | —    | —               | (xxx).L     | 111  | 001             |
| (An)       | 010  | reg. number: An | # `<data>`  | —    | —               |
| (An)+      | 011  | reg. number: An | (d16,PC)    | —    | —               |
| −(An)      | 100  | reg. number: An | (d8,PC,Xn)  | —    | —               |
| (d16,An)   | 101  | reg. number: An | (bd,PC,Xn)  | —    | —               |
| (d8,An,Xn) | 110  | reg. number: An | ([bd,PC,Xn],od) | — | —              |
| (bd,An,Xn) | 110  | reg. number: An | ([bd,PC],Xn,od) | 111 | 011          |
| ([bd,An,Xn],od) | 110 | reg. number: An |  |  |  |

Coprocessor Condition field — Specifies the coprocessor condition to be tested. This field is passed to the coprocessor, which provides directives to the main processor for processing this instruction.

---

## Page 309

# cpTRAPcc

## Trap on Coprocessor Condition

### Operation
If cpcc true then TRAP

### Assembler
cpTRAPcc

### Syntax
cpTRAPcc #<data>

### Attributes
Size = (Word, Long)

### Description
If the selected coprocessor condition is true, the processor initiates exception processing. The vector number is generated to reference the cpTRAPcc exception vector, the stacked program counter is the address of the next instruction. If the selected condition not true, no operation is performed, and execution continues with the next instruction. The coprocessor determines the specific condition from the condition word which follows the operation word. Following the condition word is a user-defined data operand specified as immediate data, to be used by the trap handler routine.

### Condition Codes
Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | Cp-Id | 0  | 0  | 0  | 1  | 1  | 1  | 1  | 1  | Op-Mode |
| 0  | 0  | 0  | 0  | 0  | 0  | 0  | 0  | Coprocessor Condition |

Optional Coprocessor Defined Extension Words

Optional Word

or Long Word Operand

### Instruction Fields

- **Cp-ID field** — Identifies the coprocessor that is to process this operation.
- **Op-Mode field** — Selects the instruction form.
  - 010—Instruction is followed by one operand word.
  - 011—Instruction is followed by two operand words.
  - 100—Instruction has no following operand words.
- **Coprocessor Condition field** — Specifies the coprocessor condition to be tested.
  This field is passed to the coprocessor, which provides directives to the main processor for processing this instruction.

---

## Page 310

# DBcc Test Condition, Decrement, and Branch

**Operation:**  
If condition false  
&nbsp;&nbsp;&nbsp;&nbsp;then (Dn − 1 → Dn;  
&nbsp;&nbsp;&nbsp;&nbsp;If Dn ≠ −1  
&nbsp;&nbsp;&nbsp;&nbsp;then PC + d → PC)

**Assembler**  
**Syntax:** DBcc Dn,<label>

**Attributes:** Size = (Word)

**Description:** This instruction is a looping primitive of three parameters: a condition, a counter (data register), and a displacement. The instruction first tests the condition to determine if the termination condition for the loop has been met, and if so, no operation is performed. If the termination condition is not true, the low order 16 bits of the counter data register are decremented by one. If the result is −1, the counter is exhausted and execution continues with the next instruction. If the result is not equal to −1, execution continues at the location indicated by the current value of the PC plus the sign-extended 16-bit displacement. The value in the PC is the current instruction location plus two.

“cc” may specify the following conditions:

| CC |                     |        |                       |        |                       |
|----|---------------------|--------|-----------------------|--------|-----------------------|
| CC | carry clear         | 0100   | C                     | LS     | low or same           |
| CS | carry set           | 0101   | C                     | LT     | less than             |
| EQ | equal               | 0111   | Z                     | MI     | minus                 |
| F  | never true          | 0001   | 0                     | NE     | not equal             |
| GE | greater or equal    | 1100   | N•V+¬N•¬V             | PL     | plus                  |
| GT | greater than        | 1110   | N•¬V+¬N•V•Z           | T      | always true           |
| HI | high                | 0010   | C•¬Z                  | VC     | overflow clear        |
| LE | less or equal       | 1111   | Z+N•V+¬N•¬V           | VS     | overflow set          |

**Condition Codes:** Not affected.

**Instruction Format:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | Condition | 1 | 1 | 0 | 0 | 0 | 1 | Register |

**Instruction Fields:**

- Condition field — One of the sixteen conditions discussed in description.
- Register field — Specifies the data register which is the counter.
- Displacement field — Specifies the distance of the branch (in bytes).

**Notes:**

1. The terminating condition is like that defined by the UNTIL loop constructs of high-level languages. For example: DBMI can be stated as “decrement and branch until minus”.

---

## Page 311

# DBcc

## Test Condition, Decrement, and Branch

2. Most assemblers accept DBRA for DBF for use when no condition is required for termination of a loop.  

3. There are two basic ways of entering a loop: at the beginning or by branching to the trailing DBcc instruction. If a loop structure terminated with DBcc is entered at the beginning, the control index count must be one less than the number of loop executions desired. This count is useful for indexed addressing modes and dynamically specified bit operations. However, when entering a loop by branching directly to the trailing DBcc instruction, the control index should equal the loop execution count. In this case, if a zero count occurs, the DBcc instruction will not branch, causing a complete bypass of the main loop.  

B-78

---

## Page 312

# DIVS DIVSL

## Signed Divide

### Operation: 
Destination/Source → Destination

| Assembler           | Syntax                 |
|---------------------|------------------------|
| DIVS.W <ea>,Dn      | 32/16 → 16r:16q        |
| DIVS.L <ea>,Dq      | 32/32 → 32q            |
| DIVS.L <ea>,Dr:Dq   | 64/32 → 32r:32q        |
| DIVSL.L <ea>,Dr:Dq  | 32/32 → 32r:32q        |

### Attributes: 
Size=(Word, Long)

### Description: 
Divide the destination operand by the source and store the result in the destination. The operation is performed using signed arithmetic.

The instruction has a word form and three long forms. For the word form, the destination operand is a long word and the source operand is a word. The result is 32-bits, such that the quotient is in the lower word (least significant 16 bits) of the destination and the remainder is in the upper word (most significant 16 bits) of the destination. Note that the sign of the remainder is the same as the sign of the dividend.

For the first long form, the destination operand is a long word and the source operand is a long word. The result is a long quotient, and the remainder is discarded.

For the second long form, the destination operand is a quad word, contained in any two data registers, and the source operand is a long word. The result is a long word quotient and a long word remainder.

For the third long form, the destination operand is a long word and the source operand is a long word. The result is a long word quotient and a long word remainder.

Two special conditions may arise during the operation:  
1. Division by zero causes a trap.  
2. Overflow may be detected and set before completion of the instruction. If overflow is detected, the condition is flagged but the operands are unaffected.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | * | 0 |

- **N** Set if the quotient is negative. Cleared otherwise. Undefined if overflow or divide by zero.
- **Z** Set if the quotient is zero. Cleared otherwise. Undefined if overflow or divide by zero.
- **V** Set if division overflow is detected. Cleared otherwise.
- **C** Always cleared.
- **X** Not affected.

---

## Page 313

# DIVS DIVSL

## Signed Divide

### Instruction Format (word form):

```
15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0
1  | 0  | 0  | 0  | Register Dn | 1 | 1 | 1 | Mode | Register
```

### Instruction Fields:

Register field — Specifies any of the eight data registers. This field always specifies the destination operand.

Effective Address field — Specifies the source operand. Only data addressing modes are allowed as shown:

| Addr. Mode     | Mode           | Register        |
|----------------|----------------|-----------------|
| Dn             | 000            | reg. number:Dn  |
| An             | —              | —               |
| (An)           | 010            | reg. number:An  |
| (An)+          | 011            | reg. number:An  |
| -(An)          | 100            | reg. number:An  |
| (d16,An)       | 101            | reg. number:An  |
| (d8,An,Xn)     | 110            | reg. number:An  |
| (bd,An,Xn)     | 110            | reg. number:An  |
| ([bd,An],Xn)   | 110            | reg. number:An  |
| ([bd,An],Xn,od)| 110            | reg. number:An  |

| Addr. Mode     | Mode           | Register        |
|----------------|----------------|-----------------|
| (xxx).W        | 111            | 000             |
| (xxx).L        | 111            | 001             |
| #<data>        | 111            | 100             |
| (d16,PC)       | 111            | 010             |
| (d8,PC,Xn)     | 111            | 011             |
| (bd,PC,Xn)     | 111            | 011             |
| ([bd,PC],Xn)   | 111            | 011             |
| ([bd,PC],Xn,od)| 111            | 011             |

**Note:** Overflow occurs if the quotient is larger than a 16-bit signed integer.

### Instruction Format (long form):

```
15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0
0  | 1  | 0  | 0  | 1  | 1  | 0  | 0 | 0 | 0 | 1 | Mode | Register Dr
```

#### Instruction Fields:

Effective Address field — Specifies the source operand. Only data addressing modes are allowed as shown:

Page: B-80

---

## Page 314

# DIVS DIVSL
## Signed Divide

| Addr. Mode     | Mode           | Register          | Addr. Mode           | Mode | Register         |
|----------------|----------------|-------------------|----------------------|------|------------------|
| Dn             | 000            | reg. number:Dn    | (xxx).W              | 111  | 000              |
| An             | -              | -                 | (xxx).L              | 111  | 001              |
| (An)           | 010            | reg. number:An    | #<data>              | 111  | 100              |
| (An)+          | 011            | reg. number:An    | (d16,PC)             | 111  | 010              |
| -(An)          | 100            | reg. number:An    | (d8,PC,Xn)           | 111  | 011              |
| (d16,An)       | 101            | reg. number:An    | (bd,PC,Xn)           | 111  | 011              |
| (d8,An,Xn)     | 110            | reg. number:An    | ([bd,PC,Xn],od)      | 111  | 011              |
| (bd,An,Xn)     | 110            | reg. number:An    | ([bd,PC,Xn],od)      | 111  | 011              |
| ([bd,An,Xn],od)| 110            | reg. number:An    |                      |      |                  |

Register Dq field — Specifies a data register for the destination operand. The low order 32 bits of the dividend comes from this register, and the 32-bit quotient is loaded into this register.  
Sz field — Selects a 32 or 64 bit division operation.  
0—32-bit dividend is in Register Dq.  
1—64-bit dividend is in Dr:Dq.  
Register Dr field — After the division, the 32-bit remainder is loaded into this register. If Dr = Dq, only the quotient is returned. If Sz is 1, this field also specifies the data register in which the high order 32 bits of the dividend is located.

B-81

---

## Page 315

# DIVU DIVUL

## Unsigned Divide

### Operation
Destination/Source → Destination

### Assembler
DIVU.W `<ea>`, Dn 32/16 → 16r:16q  
DIVUL.L `<ea>`, Dn 32/32 → 32q  
DIVUL.L `<ea>`, Dr:Dq 64/32 → 32r:32q  
DIVUL.L `<ea>`, Dr:Dq 32/32 → 32r:32q  

### Attributes
Size = (Word, Long)

### Description
Divide the destination operand by the source and store the result in the destination. The operation is performed using unsigned arithmetic.

The instruction has a word form and three long forms. For the word form, the destination operand is a long word and the source operand is a word. The result is 32-bits, such that the quotient is in the lower word (least significant 16 bits) of the destination and the remainder is in the upper word (most significant 16 bits) of the destination. Note that the sign of the remainder is the same as the sign of the dividend.

For the first long form, the destination operand is a long word and the source operand is a long word. The result is a long word quotient, and the remainder is discarded.

For the second long form, the destination operand is a quad word, contained in any two data registers, and the source operand is a long word. The result is a long word quotient and a long word remainder.

For the third long form, the destination operand is a long word and the source operand is a long word. The result is a long word quotient and a long word remainder.

Two special conditions may arise:
1. Division by zero causes a trap.
2. Overflow may be detected and set before completion of the instruction. If overflow is detected, the condition is flagged but the operands are unaffected.

### Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | * | 0 |

N - Set if the quotient is negative. Cleared otherwise. Undefined if overflow or divide by zero.  
Z - Set if the quotient is zero. Cleared otherwise. Undefined if overflow or divide by zero.  
V - Set if division overflow is detected. Cleared otherwise.  
C - Always cleared.  
X - Not affected.

---

## Page 316

# DIVU DIVUL

## Unsigned Divide

### Instruction Format (word form):

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 0  | 0  | Register Dn | 0 | 1 | 1 | Effective Address Mode | Register |

### Instruction Fields:

Register field — Specifies any of the eight data registers. This field always specifies the destination operand.  
Effective Address field — Specifies the source operand. Only data addressing modes are allowed as shown:

| Addr. Mode | Mode       | Register         |
|------------|------------|------------------|
| Dn         | 000        | reg. number: Dn  |
| An         | —          | —                |
| (An)       | 010        | reg. number: An  |
| (An)+      | 011        | reg. number: An  |
| -(An)      | 100        | reg. number: An  |
| (d16, An)  | 101        | reg. number: An  |
| (d8, An, Xn) | 110      | reg. number: An  |
| (bd, An, Xn) | 110      | reg. number: An  |
| ([bd, An], Xn, od) | 110 | reg. number: An |
| ([bd, An, Xn], od) | 110 | reg. number: An |

| Addr. Mode    | Mode  | Register              |
|---------------|-------|-----------------------|
| (xxx).W       | 111   | 000                   |
| (xxx).L       | 111   | 001                   |
| #<data>       | 111   | 100                   |
| (d16, PC)     | 111   | 010                   |
| (d8, PC, Xn)  | 111   | 011                   |
| (bd, PC, Xn)  | 111   | 011                   |
| ([bd, PC, Xn], od) | 111 | 011               |

**Note:** Overflow occurs if the quotient is larger than a 16-bit signed integer.

### Instruction Format (long form):

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1 | 1 | 0 | 0 | 0 | 0 | 1 | Mode | Register Dr |

| 0  | Register Dq  | 0 | Sz | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

### Instruction Fields:

Effective Address field — Specifies the source operand. Only data addressing modes are allowed as shown:

---

## Page 317

# DIVU DIVUL
## Unsigned Divide

| Addr. Mode     | Mode | Register     | Addr. Mode     | Mode | Register     |
|----------------|------|--------------|----------------|------|--------------|
| Dn             | 000  | reg. number: Dn | (xxx).W       | 111  | 000          |
| An             | —    | —            | (xxx).L       | 111  | 001          |
| (An)           | 010  | reg. number: An | #<data>      | 111  | 100          |
| (An)+          | 011  | reg. number: An | (d16,PC)     | 111  | 010          |
| -(An)          | 100  | reg. number: An | (dg,PC,Xn)   | 111  | 011          |
| (d16,An)       | 101  | reg. number: An | (bd,PC,Xn)   | 111  | 011          |
| (d8,An,Xn)     | 110  | reg. number: An | ([bd,PC,Xn],od)| 111  | 011          |
| (bd,An,Xn)     | 110  | reg. number: An | ([bd,PC],Xn,od)| 111  | 011          |
| ([bd,An,Xn],od)| 110  | reg. number: An |                |      |              |
| ([bd,An],Xn,od)| 110  | reg. number: An |                |      |              |

Register Dq field — Specifies a data register for the destination operand. The low order 32 bits of the dividend comes from this register, and the 32-bit quotient is loaded into this register.

Sz field — Selects a 32 or 64 bit division operation.  
0—32-bit dividend is in Register Dq.  
1—64-bit dividend is in Dr:Dq.

Register Dr field — After the division, the 32-bit remainder is loaded into this register. If Dr = Dq, only the quotient is returned. If Sz is 1, this field also specifies the data register in which the high order 32 bits of the dividend is located.

B-84

---

## Page 318

# EOR

## Exclusive OR Logical

### Operation:
Source ⊕ Destination → Destination

### Assembler Syntax:
EOR Dn,< ea >

### Attributes:
Size = (Byte, Word, Long)

### Description:
Exclusive OR the source operand to the destination operand and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. This operation is restricted to data registers as the source operand. The destination operand is specified in the effective address field.

### Condition Codes:

|   | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N**: Set if the most significant bit of the result is set. Cleared otherwise.
- **Z**: Set if the result is zero. Cleared otherwise.
- **V**: Always cleared.
- **C**: Always cleared.
- **X**: Not affected.

### Instruction Format (word form):

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7   | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|-----|----|----|----|----|----|----|----|
| 1  | 0  | 1  | 1  | Register Dn | Op-Mode | Effective Address Mode | Register |

### Instruction Fields:
- **Register field** — Specifies any of the eight data registers.
- **Op-Mode field** —

| Byte | Word | Long | Operation                     |
|------|------|------|-------------------------------|
| 100  | 101  | 110  | < ea > ⊕ < Dn > → < ea > |

- **Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown:

---

## Page 319

# EOR

## Exclusive OR Logical

| Addr. Mode     | Mode | Register       |
|----------------|------|----------------|
| Dn             | 000  | reg. number: Dn|
| An             | —    | —              |
| (An)           | 010  | reg. number: An|
| (An)+          | 011  | reg. number: An|
| -(An)          | 100  | reg. number: An|
| (d16,An)       | 101  | reg. number: An|
| (d8,An,Xn)     | 110  | reg. number: An|
| (bd,An,Xn)     | 110  | reg. number: An|
| ([bd,An,Xn],od)| 110  | reg. number: An|
| ([bd,An],Xn,od)| 110  | reg. number: An|

| Addr. Mode     | Mode | Register       |
|----------------|------|----------------|
| (xxx).W        | 111  | 000            |
| (xxx).L        | 111  | 001            |
| #<data>        | —    | —              |
| (d16,PC)       | —    | —              |
| (d8,PC,Xn)     | —    | —              |
| (bd,PC,Xn)     | —    | —              |
| ([bd,PC,Xn],od)| —    | —              |
| ([bd,PC],Xn,od)| —    | —              |

**Note:** Memory to data register operations are not allowed. EORI is used when the source is immediate data. Most assemblers automatically make this distinction.

---

## Page 320

# EORI

## Exclusive OR Immediate

**Operation:**  
Immediate Data ⊕ Destination → Destination

**Assembler Syntax:**  
`EORI #<data>,<ea>`

**Attributes:**  
Size = (Byte, Word, Long)

**Description:**  
Exclusive OR the immediate data to the destination operand and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. The immediate data matches the operation size.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| — | * | * | 0 | 0 |

- N: Set if the most significant bit of the result is set. Cleared otherwise.
- Z: Set if the result is zero. Cleared otherwise.
- V: Always cleared.
- C: Always cleared.
- X: Not affected.

## Instruction Format:

| 15  | 14  | 13  | 12 | 11 | 10 | 9  | 8  | 7   | 6   | 5   | 4  | 3  | 2  | 1  | 0       |
|-----|-----|-----|----|----|----|----|----|-----|-----|-----|----|----|----|----|---------|
| 0   | 0   | 0   | 1  | 0  | 1  | 0  | Size | Effective Address Mode | Register |

- **Word Data (16 Bits)**
- **Byte Data (8 Bits)**
- **Long Data (32 Bits, including Previous Word)**

## Instruction Fields:

Size field — Specifies the size of the operation:
- 00—byte operation.
- 01—word operation.
- 10—long operation.

Effective Address field — Specifies the destination operand. Only data alterable addressing modes are allowed as shown.

---

## Page 321

# EORI

## Exclusive OR Immediate

| Addr. Mode          | Mode  | Register     |
|---------------------|-------|--------------|
| Dn                  | 000   | reg. number: Dn |
| An                  | —     | —            |
| (An)                | 010   | reg. number: An |
| (An)+               | 011   | reg. number: An |
| -(An)               | 100   | reg. number: An |
| (d16, An)           | 101   | reg. number: An |
| (d8, An, Xn)        | 110   | reg. number: An |
| (bd, An, Xn)        | 110   | reg. number: An |
| ([bd, An, Xn], od)  | 110   | reg. number: An |
| ([bd, An], Xn, od)  | 110   | reg. number: An |

| Addr. Mode          | Mode  | Register     |
|---------------------|-------|--------------|
| (xxx).W             | 111   | 000          |
| (xxx).L             | 111   | 001          |
| #<data>             | —     | —            |
| (d16, PC)           | —     | —            |
| (d8, PC, Xn)        | —     | —            |
| (bd, PC, Xn)        | —     | —            |
| ([bd, PC, Xn], od)  | —     | —            |
| ([bd, PC], Xn, od)  | —     | —            |

### Immediate field

(Data immediately following the instruction):
- If size = 00, then the data is the low order byte of the immediate word.
- If size = 01, then the data is the entire immediate word.
- If size = 10, then the data is next two immediate words.

---

## Page 322

# EORI to CCR
## Exclusive OR Immediate to Condition Code

**Operation:**  
Source ⊕ CCR → CCR

**Assembler Syntax:**  
EORI #<data>, CCR

**Attributes:**  
Size = (Byte)

**Description:**  
Exclusive OR the immediate operand with the condition codes and store the result in the low-order byte of the status register.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Changed if bit 3 of immediate operand is one. Unchanged otherwise.
- **Z** Changed if bit 2 of immediate operand is one. Unchanged otherwise.
- **V** Changed if bit 1 of immediate operand is one. Unchanged otherwise.
- **C** Changed if bit 0 of immediate operand is one. Unchanged otherwise.
- **X** Changed if bit 4 of immediate operand is one. Unchanged otherwise.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 0  | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 1 | 0 | 0 |
| 0  | 0  | 0  | 0  | 0  | 0  | 0 | 0 | Byte Data (8 Bits) |

---

## Page 323

# EORI to SR

**Exclusive OR Immediate to the Status Register**  
(Privileged Instruction)

## Operation
If supervisor state  
then Source ⊕ SR → SR  
else TRAP

## Assembler Syntax
EORI #<data>,SR

## Attributes
Size = (Word)

## Description
Exclusive OR the immediate operand with the contents of the status register and store the result in the status register. All bits of the status register are affected.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Changed if bit 3 of immediate operand is one. Unchanged otherwise.
- **Z** Changed if bit 2 of immediate operand is one. Unchanged otherwise.
- **V** Changed if bit 1 of immediate operand is one. Unchanged otherwise.
- **C** Changed if bit 0 of immediate operand is one. Unchanged otherwise.
- **X** Changed if bit 4 of immediate operand is one. Unchanged otherwise.

## Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 1  | 0  | 1  | 0 | 0 | 0 | 1 | 1 | 1 | 1 | 1 | 0 | 0 |

Word Data (16 Bits)  

B-90

---

## Page 324

# EXG

## Exchange Registers

**Operation:** Rx↔Ry

**Assembler** EXG Dx,Dy  
**Syntax:** EXG Ax,Ay  
EXG Dx,Ay  

**Attributes:** Size = (Long)

**Description:** Exchange the contents of two registers. This exchange is always a long (32 bit) operation. Exchange works in three modes:
1. Exchange data registers.
2. Exchange address registers.
3. Exchange a data register and an address register.

**Condition Codes:** Not affected.

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 0  | Register Rx | 1 | Op-Mode | Register Ry |

**Instruction Fields:**

- **Register Rx field** — Specifies either a data register or an address register depending on the mode. If the exchange is between data and address registers, this field always specifies the data register.
  
- **Op-Mode field** — Specifies whether exchanging:
  - 01000—data registers.
  - 01001—address registers.
  - 10001—data register and address register.

- **Register Ry field** — Specifies either a data register or an address register depending on the mode. If the exchange is between data and address registers, this field always specifies the address register.

---

## Page 325

# EXT EXTB

## Sign Extend

### Operation:
Destination Sign-extended → Destination

### Assembler Syntax:
- **EXT.W Dn**: extend byte to word
- **EXTB.W Dn**: extend word to long word
- **EXTB.L Dn**: extend byte to long word

### Attributes:
Size = (Word, Long)

### Description:
Extend the sign bit of a data register from a byte to a word, from a word to a long word, or from a byte to a long word operand, depending on the size selected. If the operation is word, bit (7) of the designated data register is copied to bits (15:8) of that data register. If the operation is long, bit (15) of the designated data register is copied to bits (31:16) of the data register. The EXTB form copies bit (7) of the designated register to bits (31:8) of the data register.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- N: Set if the result is negative. Cleared otherwise.
- Z: Set if the result is zero. Cleared otherwise.
- V: Always cleared.
- C: Always cleared.
- X: Not affected.

### Instruction Format:

```
15  14  13  12  11  10  9   8    7  6  5  4  3  2  1  0  
0   1   0   0   1   0   0   Op-Mode  0  0  0  Register Dn 
```

### Instruction Fields:
- **Op-Mode field** — Specifies the size of the sign-extension operation:
  - 010—Sign-extend low order byte of data register to word.
  - 011—Sign-extend low order word of data register to long.
  - 111—Sign-extend low order byte of data register to long.
- **Register field** — Specifies the data register whose content is to be sign-extended.

B-92

---

## Page 326

# ILLEGAL

## Take Illegal Instruction Trap

### Operation:
- SSP − 2 → SSP; Vector Offset → (SSP);
- SSP − 4 → SSP; PC → (SSP);
- SSP − 2 → SSP; SR → (SSP);
- Illegal Instruction Vector Address → PC

### Assembler Syntax:
ILLEGAL

### Attributes:
Unsized

### Description:
This bit pattern causes an illegal instruction exception. All other illegal instruction bit patterns are reserved for future extension of the instruction set.

### Condition Codes:
Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 1 | 1 | 1 | 1 | 1 | 1 | 0 | 0 | 0 |

---

## Page 327

# JMP

## Jump

**Operation:** Destination Address → PC

**Assembler Syntax:** JMP <ea>

**Attributes:** Unsized

**Description:** Program execution continues at the effective address specified by the instruction. The address is specified by the control addressing modes.

**Condition Codes:** Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 0 | 1 | 1 | - | - | - | - | - | - | - |

### Instruction Fields:

Effective Address field — Specifies the address of the next instruction. Only control addressing modes are allowed as shown:

| Addr. Mode       | Mode | Register      |
|------------------|------|---------------|
| Dn               | —    | —             |
| An               | —    | —             |
| (An)             | 010  | reg. number:An|
| (An)+            | —    | —             |
| -(An)            | —    | —             |
| (d16,An)         | 101  | reg. number:An|
| (d8,An,Xn)       | 110  | reg. number:An|
| (bd,An,Xn)       | 110  | reg. number:An|
| ([bd,An,Xn],od)  | 110  | reg. number:An|
| ([bd,An],Xn,od)  | 110  | reg. number:An|

| Addr. Mode        | Mode | Register     |
|-------------------|------|--------------|
| (xxx).W           | 111  | 000          |
| (xxx).L           | 111  | 001          |
| #<data>           | —    | —            |
| (d16,PC)          | 111  | 010          |
| (d8,PC,Xn)        | 111  | 011          |
| (bd,PC,Xn)        | 111  | 011          |
| ([bd,PC,Xn],od)   | 111  | 011          |
| ([bd,PC],Xn,od)   | 111  | 011          |

---

## Page 328

# JSR

## Jump to Subroutine

### Operation:
SP ← 4 → SP; PC → (SP)  
Destination Address → PC

### Assembler Syntax:
JSR `<ea>`

### Attributes: 
Unsized

### Description:
The long word address of the instruction immediately following the JSR instruction is pushed onto the system stack. Program execution then continues at the address specified in the instruction.

### Condition Codes:
Not affected.

### Instruction Format:
```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
0   1   0   0   1   1   1   0  1  0  Effective Address
                             Mode  Register
```

### Instruction Fields:
Effective Address field — Specifies the address of the next instruction. Only control addressing modes are allowed as shown:

| Addr. Mode   | Mode | Register      |
|--------------|------|---------------|
| Dn           |      |               |
| An           |      |               |
| (An)         | 010  | reg. number:An|
| (An)+        |      |               |
| -(An)        |      |               |
| (d16, An)    | 101  | reg. number:An|
| (d8, An, Xn) | 110  | reg. number:An|
| (bd, An, Xn) | 110  | reg. number:An|
| ([bd, An, Xn], od) | 110 | reg. number:An|

| Addr. Mode        | Mode | Register      |
|-------------------|------|---------------|
| (xxx).W           | 111  | 000           |
| (xxx).L           | 111  | 001           |
| # `<data>`        |      |               |
| (d16, PC)         | 111  | 010           |
| (d8, PC, Xn)      | 111  | 011           |
| (bd, PC, Xn)      | 111  | 011           |
| ([bd, PC, Xn], od)| 111  | 011           |
| ([bd, PC], Xn, od)| 111  | 011           |

B-95

---

## Page 329

# LEA

## Load Effective Address

### Operation

`<ea> → An`

### Assembler Syntax

`LEA <ea>,An`

### Attributes

Size = (Long)

### Description

The effective address is loaded into the specified address register. All 32 bits of the address register are affected by this instruction.

### Condition Codes

Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | Register An | 1 | 1 | 1 | Effective Address Mode | Register |

### Instruction Fields

Register field — Specifies the address register which is to be loaded with the effective address.

Effective Address field — Specifies the address to be loaded into the address register. Only control addressing modes are allowed as shown:

| Addr. Mode       | Mode | Register         |
|------------------|------|------------------|
| Dn               |      |                  |
| An               |      |                  |
| (An)             | 010  | reg. number: An  |
| (An)+            |      |                  |
| -(An)            |      |                  |
| (d16,An)         | 101  | reg. number: An  |
| (d8,An,Xn)       | 110  | reg. number: An  |
| (bd,An,Xn)       | 110  | reg. number: An  |
| ([bd,An,Xn],od)  | 110  | reg. number: An  |

| Addr. Mode       | Mode | Register         |
|------------------|------|------------------|
| (xxx).W          | 111  | 000              |
| (xxx).L          | 111  | 001              |
| # <data>         |      |                  |
| (d16,PC)         | 111  | 010              |
| (d8,PC,Xn)       | 111  | 011              |
| (bd,PC,Xn)       | 111  | 011              |
| ([bd,PC,Xn],od)  | 111  | 011              |
| ([bd,PC],Xn,od)  | 111  | 011              |

---

## Page 330

# LINK

## Link and Allocate

**Operation:**  
SP - 4 → SP; An → (SP);  
SP → An; SP + d → SP

**Assembler**  
**Syntax:** LINK An, # <displacement>

**Attributes:** Size = (Word, Long)

**Description:** The current content of the specified address register is pushed onto the stack. After the push, the address register is loaded from the updated stack pointer. Finally, the displacement operand is added to the stack pointer. For word size operation, the displacement is the sign-extended word following the operation word. For long size operation, the displacement is the long word following the operation word. The content of the address register occupies one long word on the stack. A negative displacement is specified to allocate stack area.

**Condition Codes:** Not affected.

**Instruction Format:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 0 | 1 | 0 | 1 | 0 | Register |
| | Word Displacement |

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 1 | Register |
| | Long Displacement (High) |
| | Long Displacement (Low) |

**Instruction Fields:**  
Register field — Specifies the address register through which the link is to be constructed.  
Displacement field — Specifies the twos complement integer which is to be added to the stack pointer.

**Note:** LINK and UNLK can be used to maintain a linked list of local data and parameter areas on the stack for nested subroutine calls.

---

## Page 331

# LSL, LSR

**Logical Shift**

## Operation:
Destination Shifted by < count > → Destination

## Assembler
LSd Dx,Dy

## Syntax:
LSd #< data >,Dy  
LSd < ea >  
where d is direction, L or R

## Attributes:
Size = (Byte, Word, Long)

## Description:
Shift the bits of the operand in the direction (L or R) specified. The carry bit receives the last bit shifted out of the operand. The shift count for the shifting of a register may be specified in two different ways:

1. Immediate — the shift count is specified in the instruction (shift range 1-8).
2. Register — the shift count is contained in a data register specified in the instruction (shift count modulo 64).

The size of the operation may be specified to be byte, word, or long. The content of memory may be shifted one bit only, and the operand size is restricted to a word.

For LSL, the operand is shifted left; the number of positions shifted is the shift count. Bits shifted out of the high order bit go to both the carry and the extend bits; zeroes are shifted into the low order bit.

```
| C | → | Operand | → | 0 |
            ↑
LSL:      | X |

For LSR, the operand is shifted right; the number of positions shifted is the shift count. Bits shifted out of the low order bit go to both the carry and the extend bits; zeroes are shifted into the high order bit.

LSR:     
| 0 | → | Operand | → | C |
                     ↓
                  | X |

– Continued –

B-98
```

---

## Page 332

# LSL, LSR

## Logical Shift

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | 0 | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Always cleared.
- **C** Set according to the last bit shifted out of the operand. Cleared for a shift count of zero.
- **X** Set according to the last bit shifted out of the operand. Unaffected for a shift count of zero.

### Instruction Format (Register Shifts):

```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
 1  1  1  0  Count/ dr  Size l/r 0 1 Register
            Register
```

### Instruction Field (Register Shifts):

- **Count/Register field**:
  - If l/r = 0, the shift count is specified in this field. The values 0, 1-7 represent a range of 8, 1 to 7 respectively.
  - If l/r = 1, the shift count (modulo 64) is contained in the data register specified in this field.
- **dr field**: Specifies the direction of the shift:
  - 0—shift right.
  - 1—shift left.
- **Size field**: Specifies the size of the operation:
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
- **l/r field**:
  - If l/r = 0, Specifies immediate shift count.
  - If l/r = 1, Specifies register shift count.
- **Register field**: Specifies a data register whose content is to be shifted.

### Instruction Format (Memory Shifts):

```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
 1  1  1  0  0 0 1 dr 1 1 Effective Address Mode Register
```

### Instruction Fields (Memory Shifts):

- **dr field**: Specifies the direction of the shift:
  - 0—shift right.
  - 1—shift left.
- **Effective Address field**: Specifies the operand to be shifted. Only memory alterable addressing modes are allowed as shown.

---

## Page 333

# LSL, LSR

## Logical Shift

### LSL, LSR

| Addr. Mode   | Mode | Register     |
|--------------|------|--------------|
| Dn           | —    | —            |
| An           | —    | —            |
| (An)         | 010  | reg. number:An |
| (An)+        | 011  | reg. number:An |
| -(An)        | 100  | reg. number:An |
| (d16,An)     | 101  | reg. number:An |
| (d8,An,Xn)   | 110  | reg. number:An |
| (bd,An,Xn)   | 110  | reg. number:An |
| ([bd,An,Xn],od) | 110 | reg. number:An |
| ([bd,An],Xn,od) | 110 | reg. number:An |

| Addr. Mode     | Mode | Register     |
|----------------|------|--------------|
| (xxx).W        | 111  | 000          |
| (xxx).L        | 111  | 001          |
| #<data>        | —    | —            |
| (d16,PC)       | —    | —            |
| (d8,PC,Xn)     | —    | —            |
| (bd,PC,Xn)     | —    | —            |
| ([bd,PC,Xn],od) | —    | —            |
| ([bd,PC],Xn,od) | —    | —            |

---

## Page 334

# MOVE

**Move Data from Source to Destination**

## Operation
Source ➞ Destination

## Assembler Syntax
MOVE `<ea>,<ea>`

## Attributes
Size = (Byte, Word, Long)

## Description
Move the content of the source to the destination location. The data is examined as it is moved, and the condition codes set accordingly. The size of the operation may be specified to be byte, word, or long.

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

## Instruction Format
```
15  |  14 13  |  12   | 11 10 9  | 8  7  6 5 4 3 2 1 0
0  0 | Size   | Destination  | Source
     | Register | Mode       | Mode | Register
```

## Instruction Fields

Size field — Specifies the size of the operand to be moved:
- 01—byte operation.
- 11—word operation.
- 10—long operation.

Destination Effective Address field — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

| Addr. Mode | Mode | Register     | Addr. Mode | Mode          | Register     |
|------------|------|--------------|------------|---------------|--------------|
| Dn         | 000  | reg. number:An | (xxx).W   | 111          | 000          |
| An         | –    |                | (xxx).L   | 111          | 001          |
| (An)       | 010  | reg. number:An | # `<data>`| –            | –            |
| (An)+      | 011  | reg. number:An |            |               |               |
| -(An)      | 100  | reg. number:An | (d16,PC) | –            | –            |
| (d16,An)   | 101  | reg. number:An | (d8,PC,Xn)| 110          | reg. number:An|
| (d8,An,Xn) | 110  | reg. number:An | (bd,PC,Xn)| 110          | reg. number:An|
| ([bd,An,Xn],od) | 110  | reg. number:An | ([bd,PC],od) | –   | –            |
| ([bd,An],Xn,od) | 110 | reg. number:An | ([bd,PC],Xn,od) | – | –            |

---

## Page 335

# MOVE  
Move Data from Source to Destination

Source Effective Address field — Specifies the source operand. All addressing modes are allowed as shown:

| Addr. Mode       | Mode | Register        | Addr. Mode        | Mode | Register        |
|------------------|------|-----------------|-------------------|------|-----------------|
| Dn               | 000  | reg. number: Dn | (xxx).W           | 111  | 000             |
| An \*            | 001  | reg. number: An | (xxx).L           | 111  | 001             |
| (An)             | 010  | reg. number: An | # < data >        | 111  | 100             |
| (An)+            | 011  | reg. number: An | (d16,PC)          | 111  | 010             |
| -(An)            | 100  | reg. number: An | (d8,PC,Xn)        | 111  | 011             |
| (d16,An)         | 101  | reg. number: An | (bd,PC,Xn)        | 111  | 011             |
| (d8,An,Xn)       | 110  | reg. number: An | ([bd,PC,Xn],od)   | 111  | 011             |
| (bd,An,Xn)       | 110  | reg. number: An |                   |      |                 |
| ([bd,An,Xn],od)  | 110  | reg. number: An |                   |      |                 |
| ([bd,An],Xn,od)  | 110  | reg. number: An |                   |      |                 |

\* For byte size operation, address register direct is not allowed.

**Notes:**
1. MOVEA is used when the destination is an address register. Most assemblers automatically make this distinction.
2. MOVEQ can also be used for certain operations on data registers.

B-102

---

## Page 336

# MOVEA  
## Move Address

**Operation:** Source→Destination

**Assembler Syntax:**  
MOVEA `<ea>`,An

**Attributes:**  
Size = (Word, Long)

**Description:**  
Move the content of the source to the destination address register. The size of the operation may be specified to be word or long. Word size source operands are sign extended to 32 bit quantities before the operation is done.

**Condition Codes:**  
Not affected.

## Instruction Format:
```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
0 0 Size Destination Register 0 0 1 Mode Register
```

## Instruction Fields:
- **Size field** — Specifies the size of the operand to be moved:
  - 11—Word operation. The source operand is sign-extended to a long operand and all 32 bits are loaded into the address register.
  - 10—Long operation.

- **Destination Register field** — Specifies the destination address register.

- **Source Effective Address field** — Specifies the location of source operand. All addressing modes are allowed as shown:

| Addr. Mode      | Mode | Register         | Addr. Mode        | Mode | Register     |
|-----------------|------|------------------|-------------------|------|--------------|
| Dn              | 000  | reg. number:Dn   | (xxx).W           | 111  | 000          |
| An              | 001  | reg. number:An   | (xxx).L           | 111  | 001          |
| (An)            | 010  | reg. number:An   | # `<data>`        | 111  | 100          |
| (An)+           | 011  | reg. number:An   | (d16,PC)          | 111  | 010          |
| -(An)           | 100  | reg. number:An   | (d8,PC,Xn)        | 111  | 011          |
| (d16,An)        | 101  | reg. number:An   | (bd,PC,Xn)        | 111  | 011          |
| (d8,An,Xn)      | 110  | reg. number:An   | ([bd,PC,Xn],od)   | 111  | 011          |
| (bd,An,Xn)      | 110  | reg. number:An   | ([bd,PC],Xn,od)   | 111  | 011          |
| ([bd,An,Xn],od) | 110  | reg. number:An   |                   |      |              |
| ([bd,An],Xn,od) | 110  | reg. number:An   |                   |      |              |

B-103

---

## Page 337

# MOVE from CCR

## Move from the Condition Code Register

### Operation:
CCR → Destination

### Assembler Syntax:
MOVE CCR, `<ea>`

### Attributes:
Size = (Word)

### Description:
The content of the status register is moved to the destination location. The source operand is a word, but only the low order byte contains the condition codes. The upper byte is all zeroes.

### Condition Codes:
Not affected.

### Instruction Format:
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 0 | 1 | 1 | Effective Address | Mode | Register |

### Instruction Fields:
Effective Address field — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

| Addr. Mode | Mode | Register |
|------------|------|----------|
| Dn         | 000  | reg. number: Dn |
| An         | —    | —        |
| (An)       | 010  | reg. number: An |
| (An)+      | 011  | reg. number: An |
| -(An)      | 100  | reg. number: An |
| (d16,An)   | 101  | reg. number: An |
| (d8,An,Xn) | 110  | reg. number: An |
| (bd,An,Xn) | 110  | reg. number: An |
| ([bd,An,Xn],od) | 110  | reg. number: An |
| ([bd,An],Xn,od) | 110  | reg. number: An |

| Addr. Mode  | Mode | Register |
|-------------|------|----------|
| (xxx).W     | 111  | 000      |
| (xxx).L     | 111  | 001      |
| #<data>     | —    | —        |
| (d16,PC)    | —    | —        |
| (d8,PC,Xn)  | —    | —        |
| (bd,PC,Xn)  | —    | —        |
| ([bd,PC,Xn],od) | —    | —        |
| ([bd,PC],Xn,od) | —    | —        |

### Note:
MOVE from CCR is a word operation. AND, OR, and EOR to CCR are byte operations.

---

## Page 338

# MOVE to CCR

## Move to Condition Codes

**Operation:** Source → CCR

**Assembler Syntax:** MOVE `<ea>`,CCR

**Attributes:** Size = (Word)

**Description:** The content of the source operand is moved to the condition codes. The source operand is a word, but only the low order byte is used to update the condition codes. The upper byte is ignored.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set the same as bit 3 of the source operand.
- **Z** Set the same as bit 2 of the source operand.
- **V** Set the same as bit 1 of the source operand.
- **C** Set the same as bit 0 of the source operand.
- **X** Set the same as bit 4 of the source operand.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 0 | 0 | 0 | 1 | Effective Address| Mode | Register |

### Instruction Fields:

Effective Address field — Specifies the location of the source operand. Only data addressing modes are allowed as shown:

| Addr. Mode | Mode | Register |
|------------|------|----------|
| Dn         | 000  | reg. number:Dn |
| An         | —    | —        |
| (An)       | 010  | reg. number:An |
| (An)+      | 011  | reg. number:An |
| -(An)      | 100  | reg. number:An |
| (d16,An)   | 101  | reg. number:An |
| (d8,An,Xn) | 110  | reg. number:An |
| ([bd,An,Xn]) | 110 | reg. number:An |
| ([bd,An,Xn],od) | 110 | reg. number:An |

| Addr. Mode    | Mode | Register |
|---------------|------|----------|
| (xxx).W       | 111  | 000      |
| (xxx).L       | 111  | 001      |
| # `<data>`    | 111  | 100      |
| (d16,PC)      | 111  | 010      |
| (d8,PC,Xn)    | 111  | 011      |
| ([bd,PC,Xn])  | 111  | 011      |
| ([bd,PC,Xn],od) | 111 | 011     |
| ([bd,PC],xn,od) | i i | 0 i i   |

**Note:** MOVE to CCR is a word operation. AND, OR, and EOR to CCR are byte operations.

---

## Page 339

# MOVE from SR

## Move from the Status Register (Privileged Instruction)

### Operation:
If supervisor state  
then SR → Destination  
else TRAP

### Assembler Syntax:
MOVE SR, \<ea>

### Attributes:
Size = (Word)

### Description:
The content of the status register is moved to the destination location. The operand size is a word.

### Condition Codes:
Not affected.

### Instruction Format:
```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
0   1   0   0   0   0   0  1  1  
```
| Mode | Register |
|------|----------|

### Instruction Fields:
Effective Address field — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

| Addr. Mode       | Mode   | Register         | Addr. Mode     | Mode   | Register      |
|------------------|--------|------------------|----------------|--------|---------------|
| Dn               | 000    | reg. number: Dn  | (xxx).W        | 111    | 000           |
| An               | —      | —                | (xxx).L        | 111    | 001           |
| (An)             | 010    | reg. number: An  | # \<data>      | —      | —             |
| (An)+            | 011    | reg. number: An  | (d16,PC)       | —      | —             |
| -(An)            | 100    | reg. number: An  | (d8,PC,Xn)     | —      | —             |
| (d16,An)         | 101    | reg. number: An  | (bd,PC,Xn)     | —      | —             |
| (d8,An,Xn)       | 110    | reg. number: An  | ([bd,PC,Xn],od)| —      | —             |
| (bd,An,Xn)       | 110    | reg. number: An  | ([bd,PC],Xn,od)| —      | —             |
| ([bd,An],Xn,od)  | 110    | reg. number: An  |                |        |               |

### Note:
Use the MOVE from CCR instruction to access only the condition codes.

---

## Page 340

# MOVE to SR

## Move to the Status Register
**(Privileged Instruction)**

### Operation:
If supervisor state  
then Source→SR  
else TRAP

### Assembler Syntax:
MOVE \<ea\>,SR

### Attributes:
Size = (Word)

### Description:
The content of the source operand is moved to the status register. The source operand is a word and all bits of the status register are affected.

### Condition Codes:
Set according to the source operand.

### Instruction Format:
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | 1 | 0 | 0 | 0 | 1 | 1 | 0 | 1 | 1 | Effective Address | Mode | Register |

### Instruction Fields:
Effective Address field — Specifies the location of the source operand. Only data addressing modes are allowed as shown:

| Addr. Mode | Mode | Register |
|------------|------|----------|
| Dn | 000 | reg. number:Dn |
| An | — | — |
| (An) | 010 | reg. number:An |
| (An)+ | 011 | reg. number:An |
| -(An) | 100 | reg. number:An |
| (d16,An) | 101 | reg. number:An |
| (d8,An,Xn) | 110 | reg. number:An |
| (bd,An,Xn) | 110 | reg. number:An |
| ([bd,An],Xn,od) | 110 | reg. number:An |

| Addr. Mode | Mode | Register |
|------------|------|----------|
| (xxx).W | 111 | 000 |
| (xxx).L | 111 | 001 |
| \#\<data\> | 111 | 100 |
| (d16,PC) | 111 | 010 |
| (d8,PC,Xn) | 111 | 011 |
| (bd,PC,Xn) | 111 | 011 |
| ([bd,PC,Xn],od) | 111 | 011 |
| ([bd,PC],Xn,od) | 111 | 011 |

B-107

---

## Page 341

# MOVE USP

## Move User Stack Pointer (Privileged Instruction)

### Operation
If supervisor state  
then USP → An or An → USP  
else TRAP

### Assembler
MOVE USP,An

### Syntax
Move An,USP

### Attributes
Size = (Long)

### Description
The contents of the user stack pointer are transferred to or from the specified address register.

### Condition Codes
Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 1 | 1 | 0 | dr | Register |

### Instruction Fields

- **dr field** — Specifies the direction of transfer:  
  0—transfer the address register to the USP.  
  1—transfer the USP to the address register.

- **Register field** — Specifies the address register to or from which the user stack pointer is to be transferred.

---

## Page 342

# MOVEC

## Move Control Register (Privileged Instruction)

### Operation:
If supervisor state  
then Rc → Rn or Rn → Rc  
else TRAP

### Assembler
MOVEC Rc,Rn  

### Syntax:
MOVEC Rn,Rc

### Attributes:
Size = (Long)

### Description:
Copy the contents of the specified control register (Rc) to the specified general register or copy the contents of the specified general register to the specified control register. This is always a 32-bit transfer even though the control register may be implemented with fewer bits. Unimplemented bits are read as zeros.

### Condition Codes:
Not affected.

### Instruction Format:
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 1 | 0 | 1 | dr |

| A/D | Register | Control Register |

### Instruction Fields:
- **dr field** — Specifies the direction of the transfer:
  - 0—control register to general register.
  - 1—general register to control register.
  
- **A/D field** — Specifies the type of general register:
  - 0—data register.
  - 1—address register.

- **Register field** — Specifies the register number.
- **Control Register field** — Specifies the control register.

| Hex | Control Register |
|-----|------------------|
| 000 | Source Function Code (SFC) register. |
| 001 | Destination Function Code (DFC) register. |
| 002 | Cache Control Register (CACR). |
| 800 | User Stack Pointer (USP). |
| 801 | Vector Base Register (VBR). |
| 802 | Cache Address Register (CAAR). |
| 803 | Master Stack Pointer (MSP). |
| 804 | Interrupt Stack Pointer (ISP). |

All other codes cause an illegal instruction exception.

---

## Page 343

# MOVEM

## Move Multiple Registers

### Operation
Registers → Destination  
Source → Registers

### Assembler
MOVEM register list, `<ea>`

### Syntax
MOVEM `<ea>`, register list

### Attributes
Size = (Word, Long)

### Description
Selected registers are transferred to or from consecutive memory locations starting at the location specified by the effective address. A register is transferred if the bit corresponding to that register is set in the mask field. The instruction selects how much of each register is transferred; either the entire long word can be moved or just the low order word. In the case of a word transfer to the registers, each word is sign-extended to 32 bits (including data registers) and the resulting long word loaded into the associated register.

MOVEM allows three forms of address modes: the control modes, the predecrement mode, or the postincrement mode. If the effective address is in one of the control modes, the registers are transferred starting at the specified address and up through higher addresses. The order of transfer is from data register 0 to data register 7, then from address register 0 to address register 7.

If the effective address is the predecrement mode, only a register to memory operation is allowed. The registers are stored starting at the specified address minus two and down through lower addresses. The order of storing is from address register 7 to address register 0, then from data register 7 to data register 0. The decremented address register is updated to contain the address of the last word stored.

If the effective address is the postincrement mode, only a memory to register operation is allowed. The registers are loaded starting at the specified address and up through higher addresses. The order of loading is the same as for the control mode addressing. The incremented address register is updated to contain the address of the last word loaded plus two.

### Condition Codes
Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | dr | 0 | 0 | 1 | Sz | Effective Address | Mode | Register |

Register List Mask

---

## Page 344

# MOVEM

## Move Multiple Registers

### Instruction Fields:
- **dr field** — Specifies the direction of the transfer:
  - `0` — register to memory.
  - `1` — memory to register.
- **Sz field** — Specifies the size of the registers being transferred:
  - `0` — word transfer.
  - `1` — long transfer.
- **Effective Address field** — Specifies the memory address to or from which the registers are to be moved.

For register to memory transfers, only control alterable addressing modes or the predecrement addressing mode are allowed as shown:

| Addr. Mode   | Mode | Register     | Addr. Mode     | Mode | Register     |
|--------------|------|--------------|----------------|------|--------------|
| Dn           |      |              | (xxx).W        | 111  | 000          |
| An           |      |              | (xxx).L        | 111  | 001          |
| (An)         | 010  | reg. number:An| #\<data\>     |      |              |
| (An)+        | 011  |              | (d16,PC)       |      |              |
| -(An)        | 100  | reg. number:An| (d8,PC,Xn)    |      |              |
| (d16,An)     | 101  | reg. number:An| (bd,PC,Xn)    |      |              |
| (d8,An,Xn)   | 110  | reg. number:An| ([bd,PC,Xn],od)|      |              |
| (bd,An,Xn)   | 110  | reg. number:An| ([bd,PC,Xn],od)|      |              |
| ([bd,An,Xn],od)|110 | reg. number:An|                |      |              |
| ([bd,An,Xn],od)|110 | reg. number:An|                |      |              |

For memory to register transfers, only control addressing modes or the post-increment addressing mode are allowed as shown:

| Addr. Mode   | Mode | Register     | Addr. Mode     | Mode | Register     |
|--------------|------|--------------|----------------|------|--------------|
| Dn           |      |              | (xxx).W        | 111  | 000          |
| An           |      |              | (xxx).L        | 111  | 001          |
| (An)         | 010  | reg. number:An| #\<data\>     |      |              |
| (An)+        | 011  |              | (d16,PC)       | 111  | 010          |
| -(An)        | 100  | reg. number:An| (d8,PC,Xn)    | 111  | 011          |
| (d16,An)     | 101  | reg. number:An| (bd,PC,Xn)    | 111  | 011          |
| (d8,An,Xn)   | 110  | reg. number:An| ([bd,PC,Xn],od)| 111  | 011          |
| (bd,An,Xn)   | 110  | reg. number:An| ([bd,PC,Xn],od)| 111  | 011          |
| ([bd,An,Xn],od)|110 | reg. number:An|                |      |              |
| ([bd,An,Xn],od)|110 | reg. number:An|                |      |              |

### Register List Mask field
Specifies which registers are to be transferred. The low order bit corresponds to the first register to be transferred; the high bit corresponds to the last register to be transferred. Thus, both for control modes and for the postincrement mode addresses, the mask correspondence is:

```
15  14  13  12  11  10  9   8   7   6   5   4   3   2   1   0
A7  A6  A5  A4  A3  A2  A1  A0  D7  D6  D5  D4  D3  D2  D1  D0
```

---

## Page 345

# MOVEM

## Move Multiple Registers

while for the predecrement mode addresses, the mask correspondence is

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| D0 | D1 | D2 | D3 | D4 | D5 | D6 | D7 | A0 | A1 | A2 | A3 | A4 | A5 | A6 | A7 |

**Note:** An extra read bus cycle occurs for memory operands. This accesses an operand at one address higher than the last register image required.

---

## Page 346

# MOVEP

## Move Peripheral Data

### Operation
Source → Destination

### Assembler
MOVEP Dx,d(Ay)

### Syntax
MOVEP d(Ay),Dx

### Attributes
Size = (Word, Long)

### Description
Data is transferred between a data register and alternate bytes of memory, starting at the location specified and incrementing by two. The high order byte of the data register is transferred first and the low order byte is transferred last. The memory address is specified using the address register indirect plus 16-bit displacement addressing mode. This instruction is designed to work with 8-bit peripherals on a 16-bit data bus. If the address is even, all the transfers are made on the high order half of the data bus; if the address is odd, all the transfers are made on the low order half of the data bus. On an 8- or 32-bit bus, the instruction still accesses every other byte.

Example: Long transfer to/from an even address.

#### Byte Organization in Register

| 31                   | 24 23                 | 16 15                 | 8 7                   | 0                    |
|----------------------|-----------------------|-----------------------|-----------------------|----------------------|
| Hi-Order             | Mid-Upper             | Mid-Lower             | Low-Order             |

#### Byte Organization in Memory (low address at top)

| 15   | 8    | 7    | 0    |
|------|------|------|------|
| Hi-Order   |      |      |      |
| Mid-Upper  |      |      |      |
| Mid-Lower  |      |      |      |
| Low-Order  |      |      |      |

Example: Word transfer to/from an odd address.

#### Byte Organization in Register

| 31                   | 24 23                 | 16 15                 | 8 7                   | 0                    |
|----------------------|-----------------------|-----------------------|-----------------------|----------------------|
| Hi-Order             | Low-Order             |

#### Byte Organization in Memory (low address at top)

| 15  | 8   | 7   | 0   |
|-----|-----|-----|-----|
| Hi-Order  |     |     |     |
| Low-Order |     |     |     | 

— Continued —

B-113

---

## Page 347

# MOVEP

## Move Peripheral Data

**Condition Codes:** Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | Data Register | Op-Mode | 0 | 0 | 1 | Address Register |
| &nbsp; | &nbsp; | &nbsp; | &nbsp; | &nbsp; | Displacement | &nbsp; | &nbsp; | &nbsp; | &nbsp; |

## Instruction Fields:

- **Data Register field** — Specifies the data register to or from which the data is to be transferred.
- **Op-Mode field** — Specifies the direction and size of the operation:
  - 100—transfer word from memory to register.
  - 101—transfer long from memory to register.
  - 110—transfer word from register to memory.
  - 111—transfer long from register to memory.
- **Address Register field** — Specifies the address register which is used in the address register indirect plus displacement addressing mode.
- **Displacement field** — Specifies the displacement which is used in calculating the operand address.

---

## Page 348

# MOVEQ

## Move Quick

### Operation
Immediate Data → Destination

### Assembler Syntax
MOVEQ #<data>,Dn

### Attributes
Size = (Long)

### Description
Move immediate data to a data register. The data is contained in an 8-bit field within the operation word. The data is sign-extended to a long operand and all 32 bits are transferred to the data register.

### Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 1  | 1  | Register | 0 | Data |

### Instruction Fields
- **Register field** — Specifies the data register to be loaded.
- **Data field** — 8 bits of data which are sign extended to a long operand.

---

## Page 349

# MOVES
## Move Address Space
(Privileged Instruction)

### Operation:
If supervisor state  
the Rn → Destination [DFC] or Source [SFC] → Rn  
else TRAP

### Assembler
MOVES Rn,<ea>

### Syntax:
MOVES <ea>,Rn

### Attributes:
Size = (Byte, Word, Long)

### Description:
Move the byte, word, or long operand from the specified general register to a location within the address space specified by the destination function code (DFC) register. Or, move the byte, word, or long operand from a location within the address space specified by the source function code (SFC) register to the specified general register.

If the destination is a data register, the source operand replaces the corresponding low-order bits of that data register. If the destination is an address register, the source operand is sign-extended to 32 bits and then loaded into that address register.

### Condition Codes:
Not affected.

### Instruction Format:
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 1  | 1 | 0 | Size | Effective Address |  
| A/D| Register dr | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

### Instruction Fields:

**Size field** — Specifies the size of the operation:
- 00—byte operation.
- 01—word operation.
- 10—long operation.

**Effective Address field** — Specifies the source or destination location within the alternate address space. Only alterable memory addressing modes are allowed as shown:

B-116

---

## Page 350

# MOVES

## Move Address Space
(Privileged Instruction)

### Address Mode Table

| Addr. Mode     | Mode | Register       |
|----------------|------|----------------|
| Dn             | —    | —              |
| An             | —    | —              |
| (An)           | 010  | reg. number:An |
| (An)+          | 011  | reg. number:An |
| -(An)          | 100  | reg. number:An |
| (d16,An)       | 101  | reg. number:An |
| (d8,An,Xn)     | 110  | reg. number:An |
| (bd,An,Xn)     | 110  | reg. number:An |
| ([bd,An,Xn],od)| 110  | reg. number:An |
| ([bd,An],Xn,od)| 110  | reg. number:An |

### Additional Address Mode Table

| Addr. Mode       | Mode | Register |
|------------------|------|----------|
| (xxx).W          | 111  | 000      |
| (xxx).L          | 111  | 001      |
| #<data>          | —    | —        |
| (d16,PC)         | —    | —        |
| (d8,PC,Xn)       | —    | —        |
| (bd,PC,Xn)       | —    | —        |
| ([bd,PC,Xn],od)  | —    | —        |
| ([bd,PC],Xn,od)  | —    | —        |

### Notes

A/D field — Specifies the type of general register:
- 0 — data register.
- 1 — address register.

Register field — Specifies the register number.

dr field — Specifies the direction of the transfer:
- 0 — from <ea> to general register.
- 1 — from general register to <ea>.

---

## Page 351

# MULS

## Signed Multiply

### Operation
Source\*Destination → Destination

### Assembler
- MULS.W `<ea>`,Dn &nbsp;&nbsp; 16 × 16 → 32  
- Syntax:  
  MULS.L `<ea>`,Dl &nbsp;&nbsp; 32 × 32 → 32  
  MULS.L `<ea>`,Dh:Dl &nbsp;&nbsp; 32 × 32 → 64  

### Attributes
- Size = (Word, Long)  

### Description
Multiply two signed operands yielding a signed result. The operation is performed using signed arithmetic.

The instruction has a word form and a long form. For the word form, the multiplier and multiplicand are both word operands and the result is a long word operand. A register operand is taken from the low order word, the upper word is unused. All 32 bits of the product are saved in the destination data register.

For the long form, the multiplier and multiplicand are both long word operands and the result is either a long word or a quad word. The long word result is the low order 32 bits of the quad word result.

### Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| — | * | * | * | 0 |

- N: Set if the result is negative. Cleared otherwise.
- Z: Set if the result is zero. Cleared otherwise.
- V: Set if overflow. Cleared otherwise.
- C: Always cleared.
- X: Not affected.

Note: Overflow (V = 1) can occur only in the case of multiplying 32-bit operands to yield a 32-bit result. Overflow occurs if the high-order 32 bits of the quad word product are not the sign-extension of the low order 32 bits.

### Instruction Format (word form)

| 15 | 14 | 13 | 12 | 11 | 10 |  9 |  8 |  7 |  6 |  5 |  4 |  3 |  2 |  1 |  0 |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
|  1 |  1 |  0 |  0 | Register |  1 |  1 |  1 | Effective Address | Mode | Register |

### Instruction Fields
- **Register field** — Specifies one of the data registers. This field always specifies the destination.
- **Effective Address field** — Specifies the source operand. Only data addressing modes are allowed as shown:

---

## Page 352

# MULS

## Signed Multiply

### Addressing Modes

| Addr. Mode     | Mode | Register       |
| -------------- | ---- | -------------- |
| Dn             | 000  | reg. number:Dn |
| An             | —    | —              |
| (An)           | 010  | reg. number:An |
| (An)+          | 011  | reg. number:An |
| -(An)          | 100  | reg. number:An |
| (d16,An)       | 101  | reg. number:An |
| (d8,An,Xn)     | 110  | reg. number:An |
| (bd,An,Xn)     | 110  | reg. number:An |
| ([bd,An,Xn],od)| 110  | reg. number:An |
| ([bd,An],Xn,od)| 110  | reg. number:An |

| Addr. Mode     | Mode | Register       |
| -------------- | ---- | -------------- |
| (xxx).W        | 111  | 000            |
| (xxx).L        | 111  | 001            |
| #<data>        | 111  | 100            |
| (d16,PC)       | 111  | 010            |
| (d8,PC,Xn)     | 111  | 011            |
| (bd,PC,Xn)     | 111  | 011            |
| ([bd,PC,Xn],od)| 111  | 011            |
| ([bd,PC],Xn,od)| 111  | 011            |

### Instruction Format (long form):

```
15  14  13  12  11  10   9  8   7   6   5   4   3   2   1   0
0   1   0   0   1   1    0  0   0   0
0   Register  1  Sz  0   0  0   0   0   Effective Address
                                        Mode
                                        Register
                                        Dh
```

### Instruction Fields:

**Effective Address field** — Specifies the source operand. Only data addressing modes are allowed as shown:

| Addr. Mode     | Mode | Register       |
| -------------- | ---- | -------------- |
| Dn             | 000  | reg. number:Dn |
| An             | —    | —              |
| (An)           | 010  | reg. number:An |
| (An)+          | 011  | reg. number:An |
| -(An)          | 100  | reg. number:An |
| (d16,An)       | 101  | reg. number:An |
| (d8,An,Xn)     | 110  | reg. number:An |
| (bd,An,Xn)     | 110  | reg. number:An |
| ([bd,An,Xn],od)| 110  | reg. number:An |
| ([bd,An],Xn,od)| 110  | reg. number:An |

| Addr. Mode     | Mode | Register       |
| -------------- | ---- | -------------- |
| (xxx).W        | 111  | 000            |
| (xxx).L        | 111  | 001            |
| #<data>        | 111  | 100            |
| (d16,PC)       | 111  | 010            |
| (d8,PC,Xn)     | 111  | 011            |
| (bd,PC,Xn)     | 111  | 011            |
| ([bd,PC,Xn],od)| 111  | 011            |
| ([bd,PC],Xn,od)| 111  | 011            |

**Register Dl field** — Specifies a data register for the destination operand. The 32-bit multiplicand comes from this register, and the low order 32 bits of the product is loaded into this register.

**Sz field** — Selects a 32- or 64-bit product result.
- 0—32-bit product to be returned to Register Dl.
- 1—64-bit product to be returned to Dh:Dl.

**Register Dh field** — If Sz is 1, specifies the data register into which the high order 32 bits of the product is loaded. If Dh = Dl and Sz is 1, the results of the operation are undefined. Otherwise, this field is unused.

B-119

---

## Page 353

# MULU

## Unsigned Multiply

### Operation
Source\*Destination → Destination

### Assembler
- MULU.W `<ea>`,Dn &nbsp;&nbsp; 16 × 16 → 32
- MULU.L `<ea>`,Dl &nbsp;&nbsp; 32 × 32 → 32
- MULU.L `<ea>`,Dh:Dl &nbsp;&nbsp; 32 × 32 → 64

### Attributes
Size = (Word, Long)

### Description
Multiply two unsigned operands yielding an unsigned result. The operation is performed using unsigned arithmetic.

The instruction has a word form and a long form. For the word form, the multiplier and multiplicand are both word operands and the result is long word operand. A register operand is taken from the low order word, the upper is unused. All 32 bits of the product are saved in the destination data register.

For the long form, the multiplier and multiplicand are both long word operands and the result is either a long word or a quad word. The long word result is the low order 32 bits of the quad word result.

### Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| — | \* | \* | \* | 0 |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if overflow. Cleared otherwise.
- **C** Always cleared.
- **X** Not affected.

Note: Overflow (V = 1) can occur only in the case of multiplying 32-bit operands to yield a 32-bit result. Overflow occurs if the high-order 32 bits of the quad word product are non-zero.

### Instruction Format (word form)
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 0  | **Register** | **Effective Address** |
|    |    |    |    | Dn | 0 | 1 | 1 | Mode | Register |

### Instruction Fields
- **Register field** — Specifies one of the data registers. This field always specifies the destination.
- **Effective Address field** — Specifies the source operand. Only data addressing modes are allowed as shown:

---

## Page 354

# MULU

## Unsigned Multiply

### Table 1

| Addr. Mode    | Mode | Register     |
|---------------|------|--------------|
| Dn            | 000  | reg. number:Dn  |
| An            | —    | —            |
| (An)          | 010  | reg. number:An  |
| (An)+         | 011  | reg. number:An  |
| -(An)         | 100  | reg. number:An  |
| (d16,An)      | 101  | reg. number:An  |
| (d8,An,Xn)    | 110  | reg. number:An  |
| (bd,An,Xn)    | 110  | reg. number:An  |
| ([bd,An,Xn],od)| 110 | reg. number:An  |
| ([bd,An],Xn,od)| 110 | reg. number:An  |

### Table 2

| Addr. Mode          | Mode | Register     |
|---------------------|------|--------------|
| (xxx).W             | 111  | 000          |
| (xxx).L             | 111  | 001          |
| #<data>             | 111  | 100          |
| (d16,PC)            | 111  | 010          |
| (dg,PC,Xn)          | 111  | 011          |
| (bd,PC,Xn)          | 111  | 011          |
| ([bd,PC,Xn],od)     | 111  | 011          |
| ([bd,PC],Xn,od)     | 111  | 011          |

## Instruction Format (long form):

    15  14  13  12 | 11  10  9  | 8  7  6  5  | 4  3  2  1  0
    0   1   0   0 |  1   1  0  | 0  0  0  0  | 0  Mode  Register
    0  Register   | Sz         | 0  0  0  0  | 0  0  0  0
                   Effective Address

## Instruction Fields:

**Effective Address field** — Specifies the source operand. Only data addressing modes are allowed as shown:

| Addr. Mode    | Mode | Register     |
|---------------|------|--------------|
| Dn            | 000  | reg. number:Dn  |
| An            | —    | —            |
| (An)          | 010  | reg. number:An  |
| (An)+         | 011  | reg. number:An  |
| -(An)         | 100  | reg. number:An  |
| (d16,An)      | 101  | reg. number:An  |
| (d8,An,Xn)    | 110  | reg. number:An  |
| (bd,An,Xn)    | 110  | reg. number:An  |
| ([bd,An,Xn],od)| 110 | reg. number:An  |
| ([bd,An],Xn,od)| 110 | reg. number:An  |

**Register Dl field** — Specifies a data register for the destination operand.

The 32-bit multiplicand comes from this register, and the low order 32 bits of the product is loaded into this register.

- **Sz field** — Selects a 32- or 64-bit product result.
  - 0—32-bit product to be returned to Register Dl.
  - 1—64-bit product to be returned to Dh:Dl.

**Register Dh field** — If Sz is 1, specifies the data register into which the high order 32 bits of the product is loaded. If Dh = Dl and Sz is 1, the results of the operation are undefined. Otherwise, this field is unused.

B-121

---

## Page 355

# NBCD  
Negate Decimal with Extend  

## Operation  
0 − Destination\(_{10}\) − X → Destination  

## Assembler  
**Syntax:**  
```
NBCD <ea>
```

## Attributes  
**Size = (Byte)**  

## Description  
The operand addressed as the destination and the extend bit are subtracted from zero. The operation is performed using decimal arithmetic. The result is saved in the destination location. This instruction produces the tens complement of the destination if the extend bit is clear, the nines complement if the extend bit is set. This is a byte operation only.

## Condition Codes  

| X | N | Z | V | C |
|---|---|---|---|---|
| * | U | * | U | * |

- **N** Undefined.
- **Z** Cleared if the result is non-zero. Unchanged otherwise.
- **V** Undefined.
- **C** Set if a borrow (decimal) was generated. Cleared otherwise.
- **X** Set the same as the carry bit.

**NOTE**  
Normally the Z condition code bit is set via programming before the start of an operation. This allows successful tests for zero results upon completion of multiple precision operations.

## Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | 1 | 0 | 0 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | Effective Address Mode | Register |

## Instruction Fields  
**Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown:

---

## Page 356

# NBCD

## Negate Decimal with Extend

| Addr. Mode       | Mode | Register       |
|------------------|------|----------------|
| Dn               | 000  | reg. number:Dn |
| An               |      |                |
| (An)             | 010  | reg. number:An |
| (An)+            | 011  | reg. number:An |
| -(An)            | 100  | reg. number:An |
| (d16,An)         | 101  | reg. number:An |
| (d8,An,Xn)       | 110  | reg. number:An |
| ([bd,An,Xn],od)  | 110  | reg. number:An |
| ([bd,An],Xn,od)  | 110  | reg. number:An |

| Addr. Mode        | Mode | Register       |
|-------------------|------|----------------|
| (xxx).W           | 111  | 000            |
| (xxx).L           | 111  | 001            |
| #<data>           |      |                |
| (d16,PC)          |      |                |
| (d8,PC,Xn)        |      |                |
| (bd,PC,Xn)        |      |                |
| ([bd,PC,Xn],od)   |      |                |
| ([bd,PC],Xn,od)   |      |                |

B-123

---

## Page 357

# NEG

## Negate

**Operation:**  
0 – Destination → Destination

**Assembler Syntax:**  
NEG `<ea>`

**Attributes:**  
Size = (Byte, Word, Long)

**Description:**  
The operand addressed as the destination is subtracted from zero. The result is stored in the destination location. The size of the operation may be specified to be byte, word, or long.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Cleared if the result is zero. Set otherwise.
- **X** Set the same as the carry bit.

## Instruction Format:

    15  14  13  12  11  10   9   8   7  6  5  4  3  2  1  0  
     0   1   0   0   0   1   0   0  Size  Effective Address
                                        Mode   Register

## Instruction Fields:

- **Size field** — Specifies the size of the operation.
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.

- **Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown:

| Addr. Mode  | Mode | Register       | Addr. Mode   | Mode | Register       |
|-------------|------|----------------|--------------|------|----------------|
| Dn          | 000  | reg. number:Dn | (xxx).W      | 111  | 000            |
| An          | —    | —              | (xxx).L      | 111  | 001            |
| (An)        | 010  | reg. number:An | # `<data>`   | —    | —              |
| (An)+       | 011  | reg. number:An | (d16,PC)     | —    | —              |
| - (An)      | 100  | reg. number:An | (dg,PC,Xn)   | —    | —              |
| (d16,An)    | 101  | reg. number:An | (bd,PC,Xn)   | —    | —              |
| (dg,An,Xn)  | 110  | reg. number:An | ([bd,PC,Xn]) | —    | —              |
| (bd,An,Xn)  | 110  | reg. number:An | ([bd,PC,Xn],od) | — | —            |
| ([bd,An,Xn],od) | 110 | reg. number:An |             |       |                |

---

## Page 358

# NEGX

Negate with Extend

## Operation

0 − (Destination) − X → Destination

## Assembler Syntax

NEGX <ea>

## Attributes

Size = (Byte, Word, Long)

## Description

The operand addressed as the destination and the extend bit are subtracted from zero. The result is stored in the destination location. The size of the operation may be specified to be byte, word, or long.

## Condition Codes

| x | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Cleared if the result is non-zero. Unchanged otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a borrow is generated. Cleared otherwise.
- **X** Set the same as the carry bit.

**NOTE**  
Normally the Z condition code bit is set via programming before the start of an operation. This allows successful tests for zero results upon completion of multiple-precision operations.

## Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 0  | 0 | 0 | Size | Effective Address | Mode | Register |

## Instruction Fields

- **Size field** — Specifies the size of the operation.
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
- **Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown:

---

## Page 359

# NEGX

Negate with Extend

## Table 1

| Addr. Mode    | Mode | Register      |
|---------------|------|---------------|
| Dn            | 000  | reg. number: Dn |
| An            | —    | —             |
| (An)          | 010  | reg. number: An |
| (An)+         | 011  | reg. number: An |
| -(An)         | 100  | reg. number: An |
| (d16, An)     | 101  | reg. number: An |
| (d8, An, Xn)  | 110  | reg. number: An |
| (bd, An, Xn)  | 110  | reg. number: An |
| ([bd, An, Xn], od) | 110 | reg. number: An |
| ([bd, An], Xn, od) | 110 | reg. number: An |

## Table 2

| Addr. Mode       | Mode | Register |
|------------------|------|----------|
| (xxx).W          | 111  | 000      |
| (xxx).L          | 111  | 001      |
| #<data>          | —    | —        |
| (d16, PC)        | —    | —        |
| (d8, PC, Xn)     | —    | —        |
| (bd, PC, Xn)     | —    | —        |
| ([bd, PC, Xn], od) | —  | —        |
| ([bd, PC], Xn, od) | —  | —        |

---

## Page 360

# NOP

## No Operation

### Operation:
None

### Assembler Syntax:
NOP

### Attributes:
Unsized

### Description:
No operation occurs. The processor state, other than the program counter, is unaffected. Execution continues with the instruction following the NOP instruction. The NOP instruction does not complete execution until all pending bus cycles are completed. This allows synchronization of the pipeline to be accomplished, and prevents instruction overlap.

### Condition Codes:
Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 0 | 1 |

---

## Page 361

# NOT

## Logical Complement

### Operation:
~ Destination → Destination

### Assembler Syntax:
NOT `<ea>`

### Attributes:
Size = (Byte, Word, Long)

### Description:
The ones complements of the destination operand is taken and the result is stored in the destination location. The size of the operation may be specified to be byte, word, or long.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N**: Set if the result is negative. Cleared otherwise.
- **Z**: Set if the result is zero. Cleared otherwise.
- **V**: Always cleared.
- **C**: Always cleared.
- **X**: Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 0 | Size | Effective Address Mode | Register |

### Instruction Fields:
- **Size field** — Specifies the size of the operation.
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
- **Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown:

| Addr. Mode | Mode | Register    |
|------------|------|-------------|
| Dn         | 000  | reg. number: Dn |
| An         | —    | —           |
| (An)       | 010  | reg. number: An |
| (An)+      | 011  | reg. number: An |
| -(An)      | 100  | reg. number: An |
| (d16,An)   | 101  | reg. number: An |
| (d8,An,Xn) | 110  | reg. number: An |
| (bd,An,Xn) | 110  | reg. number: An |
| ([bd,An,Xn],od) | 110  | reg. number: An |
| ([bd,An],Xn,od) | 110  | reg. number: An |

| Addr. Mode  | Mode | Register     |
|-------------|------|--------------|
| (xxx).W     | 111  | 000          |
| (xxx).L     | 111  | 001          |
| #<data>     | —    | —            |
| (d16,PC)    | —    | —            |
| (d8,PC,Xn)  | —    | —            |
| (bd,PC,Xn)  | —    | —            |
| ([bd,PC,Xn],od) | — | —            |
| ([bd,PC],Xn,od) | — | —            |

B-128

---

## Page 362

# OR - Inclusive OR Logical

## Operation
**Source v Destination → Destination**

## Assembler
OR `<ea>`,Dn

**Syntax:**  
OR Dn,`<ea>`

## Attributes
**Size =** (Byte, Word, Long)

## Description
Inclusive OR the source operand to the destination operand and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. The contents of an address register may not be used as an operand.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the most significant bit of the result is set. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

## Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 0  | 0  | Register | Op-Mode | Effective Address Mode | Register |

## Instruction Fields

- **Register field** — Specifies any of the eight data registers.
- **Op-Mode field —**

| Byte | Word | Long | Operation                           |
|------|------|------|-------------------------------------|
| 000  | 001  | 010  | (<ea>)v(<Dn>)→<Dn>                  |
| 100  | 101  | 110  | (<Dn>)v(<ea>)→<ea>                  |

- **Effective Address field** —
- If the location specified is a source operand then only data addressing modes are allowed as shown:

---

## Page 363

# OR

## Inclusive OR Logical

| Addr. Mode        | Mode | Register       |
|-------------------|------|----------------|
| Dn                | 000  | reg. number:Dn |
| An                | —    | —              |
| (An)              | 010  | reg. number:An |
| (An)+             | 011  | reg. number:An |
| -(An)             | 100  | reg. number:An |
| (d16,An)          | 101  | reg. number:An |
| (d8,An,Xn)        | 110  | reg. number:An |
| (bd,An,Xn)        | 110  | reg. number:An |
| ([bd,An,Xn],od)   | 110  | reg. number:An |
| ([bd,An],Xn,od)   | 110  | reg. number:An |

| Addr. Mode        | Mode | Register      |
|-------------------|------|---------------|
| (xxx).W           | 111  | 000           |
| (xxx).L           | 111  | 001           |
| #<data>           | 111  | 100           |
| (d16,PC)          | 111  | 010           |
| (d8,PC,Xn)        | 111  | 011           |
| (bd,PC,Xn)        | 111  | 011           |
| ([bd,PC,Xn],od)   | 111  | 011           |
| ([bd,PC],Xn,od)   | 111  | 011           |

If the location specified is a destination operand then only memory alterable addressing modes are allowed as shown:

| Addr. Mode        | Mode | Register       |
|-------------------|------|----------------|
| Dn                | —    | —              |
| An                | —    | —              |
| (An)              | 010  | reg. number:An |
| (An)+             | 011  | reg. number:An |
| -(An)             | 100  | reg. number:An |
| (d16,An)          | 101  | reg. number:An |
| (d8,An,Xn)        | 110  | reg. number:An |
| (bd,An,Xn)        | 110  | reg. number:An |
| ([bd,An,Xn],od)   | 110  | reg. number:An |
| ([bd,An],Xn,od)   | 110  | reg. number:An |

| Addr. Mode      | Mode | Register      |
|-----------------|------|---------------|
| (xxx).W         | 111  | 000           |
| (xxx).L         | 111  | 001           |
| #<data>         | —    | —             |
| (d16,PC)        | —    | —             |
| (d8,PC,Xn)      | —    | —             |
| (bd,PC,Xn)      | —    | —             |
| ([bd,PC,Xn],od) | —    | —             |
| ([bd,PC],Xn,od) | —    | —             |

**Notes:**
1. If the destination is a data register, then it cannot be specified by using the destination `<ea>` mode, but must use the destination Dn mode instead.
2. ORI is used when the source is immediate data. Most assemblers automatically make this distinction.

---

## Page 364

# ORI Inclusive OR Immediate

## Operation
Immediate Data v Destination → Destination

## Assembler Syntax
ORI #<data>,<ea>

## Attributes
Size = (Byte, Word, Long)

## Description
Inclusive OR the immediate data to the destination operand and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. The size of the immediate data matches the operation size.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| — | * | * | 0 | 0 |

- **N** Set if the most significant bit of the result is set. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

## Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 0  | 0 | 0 | Size  | Effective Address Mode | Register |

| Word Data | Byte Data |
|-----------|-----------|
| Long Data |

## Instruction Fields
- **Size field** — Specifies the size of the operation.
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
  
- **Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown:

---

## Page 365

# ORI

## Inclusive OR Immediate

| Addr. Mode       | Mode | Register      |
|------------------|------|---------------|
| Dn               | 000  | reg. number:Dn  |
| An               | —    | —               |
| (An)             | 010  | reg. number:An  |
| (An)+            | 011  | reg. number:An  |
| -(An)            | 100  | reg. number:An  |
| (d16,An)         | 101  | reg. number:An  |
| (d8,An,Xn)       | 110  | reg. number:An  |
| (bd,An,Xn)       | 110  | reg. number:An  |
| ([bd,An,Xn],od)  | 110  | reg. number:An  |
| ([bd,An],Xn,od)  | 110  | reg. number:An  |

| Addr. Mode       | Mode | Register      |
|------------------|------|---------------|
| (xxx).W          | 111  | 000           |
| (xxx).L          | 111  | 001           |
| #<data>          | —    | —             |
| (d16,PC)         | —    | —             |
| (d8,PC,Xn)       | —    | —             |
| (bd,PC,Xn)       | —    | —             |
| ([bd,PC,Xn],od)  | —    | —             |
| ([bd,PC],Xn,od)  | —    | —             |

Immediate field — (Data immediately following the instruction):
- If size = 00, then the data is the low order byte of the immediate word.
- If size = 01, then the data is the entire immediate word.
- If size = 10, then the data is the next two immediate words.

---

## Page 366

# ORI to CCR

**Inclusive OR Immediate to Condition Codes**

## Operation:
Source ∨ CCR → CCR

## Assembler Syntax:
ORI #\<data\>,CCR

## Attributes:
Size = (Word)

## Description:
Inclusive OR the immediate operand with the condition codes and store the result in the low-order byte of the status register.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if bit 3 of immediate operand is one. Unchanged otherwise.
- **Z** Set if bit 2 of immediate operand is one. Unchanged otherwise.
- **V** Set if bit 1 of immediate operand is one. Unchanged otherwise.
- **C** Set if bit 0 of immediate operand is one. Unchanged otherwise.
- **X** Set if bit 4 of immediate operand is one. Unchanged otherwise.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 0  | 0 | 0 | 0 | 0 | 1 | 1 | 1 | 1 | 0 | 0 |

| 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | Byte Data (8 Bits) |

---

## Page 367

# ORI to SR

## Inclusive OR Immediate to the Status Register  
(Privileged Instruction)

**Operation:**  
If supervisor state  
then Source v SR → SR  
else TRAP

**Assembler Syntax:**  
ORI #<data>,SR

**Attributes:**  
Size = (Word)

**Description:**  
Inclusive OR the immediate operand with the contents of the status register and store the result in the status register. All bits of the status register are affected.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if bit 3 of immediate operand is one. Unchanged otherwise.
- **Z** Set if bit 2 of immediate operand is one. Unchanged otherwise.
- **V** Set if bit 1 of immediate operand is one. Unchanged otherwise.
- **C** Set if bit 0 of immediate operand is one. Unchanged otherwise.
- **X** Set if bit 4 of immediate operand is one. Unchanged otherwise.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 0  | 0 | 0 | 1 | 1 | 1 | 1 | 1 | 0 | 0 | 0 |

*Word Data (16 Bits)*

---

## Page 368

# PACK

## Operation
Source (Unpacked BCD) + adjustment → Destination (Packed BCD)

## Assembler
PACK – (Ax), – (Ay),#<adjustment>

## Syntax
PACK Dx,Dy,#<adjustment>

## Attributes
Unsized

## Description
The low four bits of each of two bytes are adjusted and packed into a single byte.

When both operands are data registers, the adjustment is added to the value contained in the source register. Bits [11:8] and [3:0] of the intermediate result are concatenated and placed in bits [7:0] of the destination register. The remainder of the destination register is unaffected.

### Source
|   | 15 | 14 | 13 | 12 | 11  | 10 | 9  | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|---|----|----|----|----|-----|----|----|---|---|---|---|---|---|---|---|---|
| Dx | x  | x  | x  | x  | a   | b  | c  | d  | x | x | x | x | e | f | g | h |

### Add Adjustment Word
|   | 15 | 14 | 13 | 12 | 11  | 10 | 9  | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|---|----|----|----|----|-----|----|----|---|---|---|---|---|---|---|---|---|
|   |    |    |    |    |    |    |    |   |   |   |   |   |   |   |   |   |

16-Bit Extension

### Resulting in
|   | 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5  | 4  | 3 | 2 | 1 | 0 |
|---|----|----|----|----|----|----|----|----|---|---|----|----|---|---|---|---|
|   | x' | x' | x' | x' | a' | b' | c' | d' | x' | x' | x' | x' | e' | f' | g' | h' |

### Destination
|   | 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5  | 4  | 3 | 2 | 1 | 0 |
|---|----|----|----|----|----|----|----|----|---|---|----|----|---|---|---|---|
| Dy | u  | u  | u  | u  | u  | u  | u  | a' | b' | c' | d' | e' | f' | g' | h' |

When the addressing mode specified is predecrement, two bytes from the source are fetched, adjusted, and concatenated. The extension word is added to the concatenated bytes. Bits [3:0] of each byte are extracted. These eight bits are concatenated to form a new byte which is then written to the destination.

### Source
|   | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|---|---|---|---|---|---|---|---|---|
|   | x  | x | x | x | a | b | c | d |
|   | x  | x | x | x | e | f | g | h |

### Concatenated Word
|   | 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|---|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
|   | x  | x  | x  | x  | a  | b  | c  | d  | x  | x  | x  | x  | e  | f  | g | h |

---

## Page 369

# PACK

## Add Adjustment Word:
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 16-Bit Extension |

## Destination:
| 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|---|---|---|---|---|---|---|---|
| a' | b' | c' | d' | e' | f' | g' | h' |

(Ay)

## Condition Code: 
Not affected.

## Instruction Format:
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 0  | 0  | Register Dy/Ay | 1 | 0 | 1 | 0 | 0 | R/M | Register Dx/Ax |

## Instruction Fields:
- **Register Dy/Ay field** — Specifies the destination register.
  - If R/M = 0, specifies a data register.
  - If R/M = 1, specifies an address register for the predecrement addressing mode.
- **R/M field** — Specifies the operand addressing mode.
  - 0—The operation is data register to data register.
  - 1—The operation is memory to memory.
- **Register Dx/Ax field** — Specifies the source register.
  - If R/M = 0, specifies a data register.
  - If R/M = 1, specifies an address register for the predecrement addressing mode.
- **Adjustment field** — Immediate data word which is added to the source operand.
  - Appropriate constants can be used to translate from ASCII or EBCDIC to BCD.

---

## Page 370

# PEA  
## Push Effective Address  

**Operation:**  
SP – 4 → SP; EA → (SP)  

**Assembler Syntax:**  
PEA `<ea>`

**Attributes:**  
Size = (Long)

**Description:**  
The effective address is computed and pushed onto the stack. A long word address is pushed onto the stack.

**Condition Codes:**  
Not affected.

## Instruction Format:  
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 | 1 | Effective Address Mode | Register |

## Instruction Fields:  

**Effective Address field –** Specifies the address to be pushed onto the stack. Only control addressing modes are allowed as shown:

| Addr. Mode     | Mode | Register        |
|----------------|------|-----------------|
| Dn             | —    | —               |
| An             | —    | —               |
| (An)           | 010  | reg. number: An |
| (An)+          | —    | —               |
| -(An)          | —    | —               |
| (d16,An)       | 101  | reg. number: An |
| (d8,An,Xn)     | 110  | reg. number: An |
| (bd,An,Xn)     | 110  | reg. number: An |
| ([bd,An],Xn,od)| 110  | reg. number: An |
| ([bd,An,Xn],od)| 110  | reg. number: An |

| Addr. Mode      | Mode | Register   |
|-----------------|------|------------|
| (xxx).W         | 111  | 000        |
| (xxx).L         | 111  | 001        |
| #<data>         | —    | —          |
| (d16,PC)        | 111  | 010        |
| (d8,PC,Xn)      | 111  | 011        |
| (bd,PC,Xn)      | 111  | 011        |
| ([bd,PC,Xn],od) | 111  | 011        |
| ([bd,PC],Xn,od) | 111  | 011        |  

B-137

---

## Page 371

# RESET

## Reset External Devices
(Privileged Instruction)

### Operation
If supervisor state  
then Assert RESET Line  
else TRAP

### Assembler Syntax
RESET

### Attributes
Unsized

### Description
The reset line is asserted, causing all external devices to be reset. The processor state, other than the program counter, is unaffected and execution continues with the next instruction.

### Condition Codes
Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 0 |

---

## Page 372

# ROL ROR

**Rotate (Without Extend)**

**Operation:** Destination Rotated by < count > → Destination

**Assembler**  
ROd Dx,Dy  
**Syntax:**  
ROd #<data>,Dy  
ROd <ea>  
where d is direction, L or R

**Attributes:** Size = (Byte, Word, Long)

**Description:**  
Rotate the bits of the operand in the direction (L or R) specified. The extend bit is not included in the rotation. The rotate count for the rotation of a register may be specified in two different ways:

1. Immediate — the rotate count is specified in the instruction (rotate range, 1-8).
2. Register — the rotate count is contained in a data register specified in the instruction.

The size of the operation may be specified to be byte, word, or long. The content of memory may be rotated by one bit only and the operand size is restricted to a word.

For ROL, the operand is rotated left; the number of positions rotated is the rotate count. Bits rotated out of the high order bit go to both the carry bit and back into the low order bit. The extend bit is not modified or used.

```
ROL:
┌───┐ ←────── ┌────────┐
│ C │         │Operand │
└───┘ ──────→ └────────┘
```

For ROR, the operand is rotated right; the number of positions rotated is the rotate count. Bits shifted out of the low order bit go to both the carry bit and back into high order bit. The extend bit is not modified or used.

```
ROR:
        ┌────────┐ ──────→ ┌───┐
←────── │Operand │         │ C │
        └────────┘ ←────── └───┘
```

B-139

---

## Page 373

# ROL ROR

**Rotate (Without Extend)**

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | * |

- **N** Set if the most significant bit of the result is set. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Always cleared.
- **C** Set according to the last bit rotated out of the operand. Cleared for a rotate count of zero.
- **X** Not affected.

## Instruction Format (Register Rotate):

```
15  14  13  12  11  10  9   8   7   6   5   4   3   2   1   0
 1   1   1   0              Rotate/          dr  Size  l/r  1   1  Register
```

## Instruction Fields (Register Rotate):

**Rotate/Register field —**  
- If l/r = 0, the rotate count is specified in this field. The values 0, 1-7 represent a range of 8, 1 to 7 respectively.
- If l/r = 1, the rotate count (modulo 64) is contained in the data register specified in this field.

**dr field** — Specifies the direction of the rotate:
- 0—rotate right.
- 1—rotate left.

**Size field** — Specifies the size of the operation:
- 00—byte operation.
- 01—word operation.
- 10—long operation.

**l/r field —** 
- If l/r = 0, specifies immediate rotate count.
- If l/r = 1, specifies register rotate count.

**Register field —** Specifies a data register whose content is to be rotated.

## Instruction Format (Memory Rotate):

```
15  14  13  12  11  10  9   8   7   6   5   4   3   2   1   0
 1   1   1   0      0  1   1     dr  1   1          Effective Address
 Mode   Register
```

— Continued —

---

## Page 374

# ROL ROR

**Rotate (without Extend)**

### Instruction Fields (Memory Rotate):
- **dr field** — Specifies the direction of the rotate:
  - 0—rotate right.
  - 1—rotate left.

Effective Address field — Specifies the operand to be rotated. Only memory alterable addressing modes are allowed as shown:

| Addr. Mode   | Mode        | Register       |
|--------------|-------------|----------------|
| Dn           |             |                |
| An           |             |                |
| (An)         | 010         | reg. number:An |
| (An)+        | 011         | reg. number:An |
| -(An)        | 100         | reg. number:An |
| (d16,An)     | 101         | reg. number:An |
| (d8,An,Xn)   | 110         | reg. number:An |
| (bd,An,Xn)   | 110         | reg. number:An |
| ([bd,An,Xn],od) | 110     | reg. number:An |
| ([bd,An],Xn,od) | 110     | reg. number:An |

| Addr. Mode     | Mode | Register |
|----------------|------|----------|
| (xxx).W        | 111  | 000      |
| (xxx).L        | 111  | 001      |
| #\<data\>      |      |          |
| (d16,PC)       |      |          |
| (d8,PC,Xn)     |      |          |
| (bd,PC,Xn)     |      |          |
| ([bd,PC,Xn],od)|      |          |
| ([bd,PC],Xn,od)|      |          |

---

## Page 375

# ROXL ROXR

## Rotate with Extend

**Operation:**  
Destination Rotated with X by `<count>` → Destination

**Assembler**  
ROXd Dx,Dy

**Syntax:**  
ROXd #`<data>`,Dy  
ROXd `<ea>`

**Attributes:**  
Size = (Byte, Word, Long)

**Description:**  
Rotate the bits of the destination operand in the direction specified. The extend bit (X) is included in the rotation. The rotate count for the rotation of a register may be specified in two different ways:  
1. **Immediate** — the rotate count is specified in the instruction (rotate range, 1-8).  
2. **Register** — the rotate count (modulo 64) is contained in a data register specified in the instruction.  

The size of the operation may be specified to be byte, word, or long. The content of memory may be rotated one bit only and the operand size is restricted to a word.

For ROXL, the operand is rotated left; the number of positions rotated is the rotate count. Bits rotated out of the high order bit go to both the carry and extend bits; the previous value of the extend bit is rotated into the low order bit.

```
ROXL:   C  ----> Operand ---->  X
```

For ROXR, the operand is rotated right; the number of positions shifted is the rotate count. Bits rotated out of the low order bit go to both the carry and extend bits; the previous value of the extend bit is rotated into the high order bit.

```
ROXR:   X  ----> Operand ---->  C
```

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the most significant bit of the result is set. Cleared otherwise.  
- **Z** Set if the result is zero. Cleared otherwise.  
- **V** Always cleared.  
- **C** Set according to the last bit rotated out of the operand. Set to the value of the extend bit for a rotate count of zero.  
- **X** Set according to the last bit rotated out of the operand. Unaffected for a rotate count of zero.

---

## Page 376

# ROXL  
# ROXR  
Rotate with Extend  

## Instruction Format (Register Rotate):

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 0  | Rotate/ Register | dr | Size | ilr | 1 | 0 | Register |

## Instruction Fields (Register Rotate):

**Count/Register field —**  
If ilr = 0, the rotate count is specified in this field. The values 0, 1-7 represent a range of 8, 1 to 7 respectively.  
If ilr = 1, the rotate count (modulo 64) is contained in the data register specified in this field.  

**dr field —** Specifies the direction of the rotate:  
0—rotate right.  
1—rotate left.  

**Size field —** Specifies the size of the operation:  
00—byte operation.  
01—word operation.  
10—long operation.  

**ilr field —**  
If ilr = 0, specifies immediate rotate count.  
If ilr = 1, specifies register rotate count.  

**Register field —** Specifies a data register whose content is to be rotated.  

## Instruction Format (Memory Rotate):

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 0  | 0  | 1  | 0 | dr | 1 | 1 | Effective Address Mode | Register |

## Instruction Fields (Memory Rotate):

**dr field —** Specifies the direction of the rotate:  
0—rotate right.  
1—rotate left.  

**Effective Address field —** Specifies the operand to be rotated. Only memory alterable addressing modes are allowed as shown:  

B-143

---

## Page 377

# ROXL  
# ROXR

### Rotate with Extend

| Addr. Mode     | Mode | Register     |
|----------------|------|--------------|
| Dn             |      |              |
| An             |      |              |
| (An)           | 010  | reg. number:An |
| (An)+          | 011  | reg. number:An |
| -(An)          | 100  | reg. number:An |
| (d16,An)       | 101  | reg. number:An |
| (d8,An,Xn)     | 110  | reg. number:An |
| (bd,An,Xn)     | 110  | reg. number:An |
| ([bd,An,Xn],od)| 110  | reg. number:An |
| ([bd,An],Xn,od)| 110  | reg. number:An |

| Addr. Mode            | Mode | Register |
|-----------------------|------|----------|
| (xxx).W               | 111  | 000      |
| (xxx).L               | 111  | 001      |
| #<data>               |      |          |
| (d16,PC)              |      |          |
| (d8,PC,Xn)            |      |          |
| (bd,PC,Xn)            |      |          |
| ([bd,PC,Xn],od)       |      |          |
| ([bd,PC],Xn,od)       |      |          |

---

## Page 378

# RTD

## Return and Deallocate Parameters

### Operation:
(SP) → PC; SP + 4 + d → SP

### Assembler Syntax:
RTD #<displacement>

### Attributes:
Unsized

### Description:
The program counter is pulled from the stack. The previous program counter value is lost. After the program counter is read from the stack, the displacement value (16 bits) is sign-extended to 32 bits and added to the stack pointer.

### Condition Codes:
Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 0 | 0 | 1 | 1 | 1 | 0 | 1 | 0 | 0 | 0 |
| \|                              Displacement                              \| 

### Instruction Field:
Displacement field — Specifies the twos complement integer which is to be sign-extended and added to the stack pointer.

---

## Page 379

# RTE

## Return from Exception  
(Privileged Instruction)

### Operation:
If supervisor state  
then (SP) → SR; SP + 2 → SP; (SP)→ PC; SP + 4 → SP;  
restore state and deallocate stack according to (SP)  
else TRAP  

**Assembler Syntax:** RTE  

**Attributes:** Unsized

### Description:
The processor state information in the exception stack frame on top of the stack is loaded into the processor. The stack format field in the format/offset word is examined to determine how much information must be restored.

**Condition Codes:** Set according to the content of the word on the stack.

### Instruction Format:
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 1 | 1 |

### Format/Offset Word (in stack frame):
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| Format | 0 | 0 | Vector Offset |

### Instruction Fields:
Format field — This 4-bit field defines the amount of information to be restored.

- **0000**—Short Format, only four words are to be removed from the top of the stack. The status register and program counter are loaded from the stack frame.
- **0001**—Throwaway Format, four words are removed from the top of stack. Only the status register is loaded, after which, the processor begins executing the RTE from the top of the active system stack. This format is used to mark the bottom of the interrupt stack.
- **0010**—Instruction Error Format, six words are removed from the top of the stack. The first four words are used as in the Short Format and the remaining two words are thrown away.
- **1000**—MC68010 Long Format, the MC68020 takes a format error exception.
- **1001**—Coprocessor Mid-Instruction Format, 10 words are removed from the top of the stack. Resumes coprocessor instruction execution.
- **1010**—MC68020 Short Format, 16 words are removed from the top of the stack. Resumes instruction execution.
- **1011**—MC68020 Long Format, 44 words are removed from the top of the stack. Resumes instruction execution.

Any others — the processor takes a format error exception.  

B-146

---

## Page 380

# RTM  
### Return from Module

**Operation:**  
Reload Saved Module State from Stack

**Assembler Syntax:**  
RTM Rn

**Attributes:**  
Unsized

**Description:**  
A previously saved module state is reloaded from the top of stack. After the module state is retrieved from the top of the stack, the caller's stack pointer is incremented by the argument count value in the module state.

**Condition Codes:**  
Set according to the content of the word on the stack.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 1  | 1 | 0 | 1 | 1 | 0 | 0 | D/A | Register |

## Instruction Fields:
**D/A field —** Specifies whether the module data pointer is in a data or an address register.  
0—the register is a data register.  
1—the register is an address register.

**Register field —** Specifies the register number for the module data area pointer which is to be restored from the saved module state. If the register specified is A7 (SP), the updated value of the register reflects the stack pointer operations, and the saved module data area pointer is lost.

---

## Page 381

# RTR

## Return and Restore Condition Codes

### Operation:
- (SP) → CCR; SP + 2 → SP;
- (SP) → PC; SP + 4 → SP

### Assembler Syntax:
RTR

### Attributes:
Unsized

### Description:
The condition codes and program counter are pulled from the stack. The previous condition codes and program counter are lost. The supervisor portion of the status register is unaffected.

### Condition Codes:
Set according to the content of the word on the stack.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 0 | 1 | 1 |

---

## Page 382

# RTS  
**Return from Subroutine**

**Operation:**  
(SP) → PC; SP + 4 → SP

**Assembler Syntax:**  
RTS

**Attributes:**  
Unsized

**Description:**  
The program counter is pulled from the stack. The previous program counter is lost.

**Condition Codes:**  
Not affected.

**Instruction Format:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 1 | 0 | 1 |

---

## Page 383

# SBCB

## Subtract Decimal with Extend

**Operation:**  
Destination\(_{10}\) – Source\(_{10}\) – X → Destination

**Assembler**  
SBCD Dx,Dy

**Syntax:**  
SBCD –(Ax), –(Ay)

**Attributes:**  
Size = (Byte)

### Description:
Subtract the source operand from the destination operand with the extend bit and store the result in the destination location. The subtraction is performed using decimal arithmetic. The operands may be addressed in two different ways:
1. Data register to data register: The operands are contained in the data registers specified in the instruction.
2. Memory to memory: The operands are addressed with the predecrement addressing mode using the address registers specified in the instruction.

This operation is a byte operation only.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | U | * | U | * |

N Undefined.  
Z Cleared if the result is non-zero. Unchanged otherwise.  
V Undefined.  
C Set if a borrow (decimal) is generated. Cleared otherwise.  
X Set the same as the carry bit.

**NOTE**  
Normally the Z condition code bit is set via programming before the start of an operation. This allows successful tests for zero results upon completion of multiple-precision operations.

### Instruction Format:

| 15 | 14 | 13 | 12  | 11   | 10   | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2  | 1  | 0  |
|----|----|-----|-----|------|------|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 0   | 0   | Register |    | R/M | Register |
|    |    |     |     | Dy/Ay    | 1  | 0   | 0   | 0 | 0   |  Dx/Ax |

### Instruction Fields:

- **Register Dy/Ay field** — Specifies the destination register.  
  If R/M = 0, specifies a data register.  
  If R/M = 1, specifies an address register for the predecrement addressing mode.

- **R/M field** — Specifies the operand addressing mode:  
  0—The operation is data register to data register.  
  1—The operation is memory to memory.

- **Register Dx/Ax field** — Specifies the source register:  
  If R/M = 0, specifies a data register.  
  If R/M = 1, specifies an address register for the predecrement addressing mode.

B-150

---

## Page 384

# Scc

## Set According to Condition

### Operation:
If Condition True  
then 1s → Destination  
else 0s → Destination

### Assembler

**Syntax:**
Scc `<ea>`

**Attributes:**  
Size =(Byte)

### Description:
The specified condition code is tested; if the condition is true, the byte specified by the effective address is set to TRUE (all ones), otherwise that byte is set to FALSE (all zeroes). “cc” may specify the following conditions:

|      |      |     |    |     |      |      |     |
|------|------|-----|----|-----|------|------|-----|
| CC   | 0100 | C   | LS | low or same | 0011 | C+Z |
| CS   | 0101 | C   | LT | less than   | 1101 | N+V+N-V |
| EQ   | 0111 | Z   | MI | minus       | 1011 | N   |
| F    | 0001 | 0   | NE | not equal   | 0110 | Z   |
| GE   | 1100 | N+V-N-V | PL | plus  | 1010 | N   |
| GT   | 1110 | N-V+Z-N-V+Z | T | always true | 0000 | 1   |
| HI   | 0010 | C+Z | VC | overflow clear | 1000 | V   |
| LE   | 1111 | Z+N-V+N-V | VS | overflow set   | 1001 | V   |

**Condition Codes:** Not affected.

### Instruction Format:

```
15 14 13 12 11 | 10 9 8 7 6 | 5 4 3 | 2 1 0 
-------------------------------------------------
0  1  0  1     | Condition  | 1 1   | Effective Address Mode | Register
```

### Instruction Fields:
- **Condition field** — One of sixteen conditions discussed in description.
- **Effective Address field** — Specifies the location in which the true/false byte is to be stored. Only data alterable addressing modes are allowed as shown:

| Addr. Mode  | Mode | Register       | Addr. Mode       | Mode | Register       |
|-------------|------|----------------|------------------|------|----------------|
| Dn          | 000  | reg. number: Dn| (xxx).W          | 111  | 000            |
| An          | —    | —              | (xxx).L          | 111  | 001            |
| (An)        | 010  | reg. number: An| #<data>          | —    | —              |
| (An)+       | 011  | reg. number: An|                  | —    | —              |
| -(An)       | 100  | reg. number: An| (d16,PC)         | —    | —              |
| (d16,An)    | 101  | reg. number: An| (d8,PC,Xn)       | —    | —              |
| (d8,An,Xn)  | 110  | reg. number: An| (bd,PC,Xn)       | —    | —              |
| (bd,An,Xn)  | 110  | reg. number: An| ([bd,PC,Xn],od)  | —    | —              |
| ([bd,An,Xn],od) | 110 | reg. number: An | ([bd,PC,Xn],od)  | —    | —              |

**Note:** 1. An arithmetic one and zero result may be generated by following the Scc instruction with a NEG instruction.

---

## Page 385

# STOP

## Load Status Register and Stop  
(Privileged Instruction)

### Operation:  
If supervisor state  
then Immediate Data → SR; STOP  
else TRAP  

### Assembler  
**Syntax:** STOP #\<data>  

### Attributes:  
Unsized  

### Description:  
The immediate operand is moved into the entire status register; the program counter is advanced to point to the next instruction and the processor stops fetching and executing instructions. Execution of instructions resumes when a trace, interrupt, or reset exception occurs. A trace exception will occur if the trace state is on when the STOP instruction begins execution. If an interrupt request is asserted with a priority higher than the priority level set by the immediate data, an interrupt exception occurs; otherwise, the interrupt request has no effect. If the bit of the immediate data corresponding to the S-bit is off, execution of the instruction will cause a privilege violation. External reset will always initiate reset exception processing.

### Condition Codes:  
Set according to the immediate operand.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1  | 0 | 0 | 1 | 1 | 1 | 1 | 0 | 0 | 1 |
|                         Immediate Data                               |

### Instruction Fields:  
Immediate field — Specifies the data to be loaded into the status register.

---

## Page 386

# SUB

## Subtract Binary

### Operation:
Destination - Source → Destination

**Assembler:**  
SUB `<ea>`,Dn

**Syntax:**  
SUB Dn,`<ea>`

**Attributes:**  
Size = (Byte, Word, Long)

### Description:
Subtract the source operand from the destination operand and store the result in the destination. The size of the operation may be specified to be byte, word, or long. The mode of the instruction indicates which operand is the source and which is the destination as well as the operand size.

### Condition Codes:
| x | N | z | v | c |
|---|---|---|---|---|
| * | * | * | * | * |

- **N:** Set if the result is negative. Cleared otherwise.  
- **Z:** Set if the result is zero. Cleared otherwise.  
- **V:** Set if an overflow is generated. Cleared otherwise.  
- **C:** Set if a borrow is generated. Cleared otherwise.  
- **X:** Set the same as the carry bit.

### Instruction Format:
```
 15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
| 1 | 0 | 0 | 1 |     Register    |        Op-Mode       | Effective Address |
|                       Mode                        |     Register    |
```

### Instruction Fields:
- **Register field:** Specifies any of the eight data registers.
- **Op-Mode field:**

  | Byte | Word | Long | Operation                  |
  |------|------|------|----------------------------|
  | 000  | 001  | 010  | `<ea>` - `<Dn>` → `<Dn>`  |
  | 100  | 101  | 110  | `<Dn>` - `<ea>` → `<ea>`  |

- **Effective Address field:** Determines addressing mode.  
  If the location specified is a source operand, then all addressing modes are allowed as shown:

---

## Page 387

# SUB

## Subtract Binary

| Addr. Mode   | Mode | Register      | Addr. Mode      | Mode | Register      |
|--------------|------|---------------|-----------------|------|---------------|
| Dn           | 000  | reg. number: Dn | (xxx).W        | 111  | 000           |
| An*          | 001  | reg. number: An | (xxx).L        | 111  | 001           |
| (An)         | 010  | reg. number: An | #<data>        | 111  | 100           |
| (An)+        | 011  | reg. number: An | (d16,PC)       | 111  | 010           |
| -(An)        | 100  | reg. number: An | (d8,PC,Xn)     | 111  | 011           |
| (d16,An)     | 101  | reg. number: An | (bd,PC,Xn)     | 111  | 011           |
| (d8,An,Xn)   | 110  | reg. number: An | ([bd,PC,Xn])od | 111  | 011           |
| (bd,An,Xn)   | 110  | reg. number: An | ([bd,PC,Xn],od)| 111  | 011           |
| ([bd,An,Xn],od) | 110 | reg. number: An |               |      |               |

*For byte size operation, address register direct is not allowed.

If the location specified is a destination operand, then only alterable memory addressing modes are allowed as shown:

| Addr. Mode   | Mode | Register      | Addr. Mode      | Mode | Register      |
|--------------|------|---------------|-----------------|------|---------------|
| Dn           |      |               | (xxx).W        | 111  | 000           |
| An           |      |               | (xxx).L        | 111  | 001           |
| (An)         | 010  | reg. number: An | #<data>        |      |               |
| (An)+        | 011  | reg. number: An | (d16,PC)       |      |               |
| -(An)        | 100  | reg. number: An | (d8,PC,Xn)     |      |               |
| (d16,An)     | 101  | reg. number: An | (bd,PC,Xn)     |      |               |
| (d8,An,Xn)   | 110  | reg. number: An | ([bd,PC,Xn])od |      |               |
| (bd,An,Xn)   | 110  | reg. number: An | ([bd,PC,Xn],od)|      |               |
| ([bd,An,Xn],od) | 110 | reg. number: An |               |      |               |

### Notes

1. If the destination is a data register, then it cannot be specified by using the destination <ea> mode, but must use the destination Dn mode instead.
2. SUBA is used when the destination is an address register. SUBI and SUBQ are used when the source is immediate data. Most assemblers automatically make this distinction.

---

## Page 388

# SUBA

## Subtract Address

### Operation

Destination - Source → Destination

### Assembler Syntax

SUBA `<ea>`,An

### Attributes

Size = (Word, Long)

### Description

Subtract the source operand from the destination address register and store the result in the address register. The size of the operation may be specified to be word or long. Word size source operands are sign extended to 32 bit quantities before the operation is done.

### Condition Codes

Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 0  | 1  | Register | Op-Mode | Effective Address Mode | Register |

### Instruction Fields

- **Register field** — Specifies any of the eight address registers. This is always the destination.
- **Op-Mode field** — Specifies the size of the operation:
  - 011—Word operation. The source operand is sign-extended to a long operand and the operation is performed on the address register using all 32 bits.
  - 111—Long operations.
- **Effective Address field** — Specifies the source operand. All addressing modes are allowed as shown:

| Addr. Mode  | Mode | Register       |
|-------------|------|----------------|
| Dn          | 000  | reg. number: Dn|
| An          | 001  | reg. number: An|
| (An)        | 010  | reg. number: An|
| (An)+       | 011  | reg. number: An|
| -(An)       | 100  | reg. number: An|
| (d16,An)    | 101  | reg. number: An|
| (d8,An,Xn)  | 110  | reg. number: An|
| (bd,An,Xn)  | 110  | reg. number: An|
| ([bd,An,Xn],od)| 110| reg. number: An|
| ([bd,An],Xn,od)| 110| reg. number: An|

| Addr. Mode  | Mode | Register       |
|-------------|------|----------------|
| (xxx).W     | 111  | 000            |
| (xxx).L     | 111  | 001            |
| #<data>     | 111  | 100            |
| (d16,PC)    | 111  | 010            |
| (d8,PC,Xn)  | 111  | 011            |
| (bd,PC,Xn)  | 111  | 011            |
| ([bd,PC,Xn],od)| 111| 011            |
| ([bd,PC],Xn,od)| 111| 011            |

---

## Page 389

# SUBI

## Subtract Immediate

**Operation:**  
Destination - Immediate Data → Destination

**Assembler Syntax:**  
SUBI #<data>,<ea>

**Attributes:**  
Size = (Byte, Word, Long)

**Description:**  
Subtract the immediate data from the destination operand and store the result in the destination location. The size of the operation may be specified to be byte, word, or long. The size of the immediate data matches the operation size.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a borrow is generated. Cleared otherwise.
- **X** Set the same as the carry bit.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 0 | 0 | Size | Effective Address |
|    |    |    |    |    |   |   | Word Data | Byte Data |
|    |    |    |    |    |   |   | Long Data |

## Instruction Fields:

- **Size field** — Specifies the size of the operation.
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.

- **Effective Address field** — Specifies the destination operand. Only data alterable addressing modes are allowed as shown.

---

## Page 390

# SUBI

## Subtract Immediate

### Addressing Modes

| Addr. Mode | Mode | Register     |
|------------|------|--------------|
| Dn         | 000  | reg. number: Dn |
| An         | —    | —            |
| (An)       | 010  | reg. number: An |
| (An)+      | 011  | reg. number: An |
| -(An)      | 100  | reg. number: An |
| (d16,An)   | 101  | reg. number: An |
| (d8,An,Xn) | 110  | reg. number: An |
| (bd,An,Xn) | 110  | reg. number: An |
| ([bd,An,Xn],od) | 110 | reg. number: An |
| ([bd,An],od) | 110 | reg. number: An |

| Addr. Mode   | Mode | Register     |
|--------------|------|--------------|
| (xxx).W      | 111  | 000          |
| (xxx).L      | 111  | 001          |
| #<data>      | —    | —            |
| (d16,PC)     | —    | —            |
| (d8,PC,Xn)   | —    | —            |
| (bd,PC,Xn)   | —    | —            |
| ([bd,PC,Xn],od) | — | —          |
| ([bd,PC],Xn,od) | — | —          |

### Immediate Field

- **Data immediately following the instruction**
  - If size = 00, then the data is the low order byte of the immediate word.
  - If size = 01, then the data is the entire immediate word.
  - If size = 10, then the data is the next two immediate words.

---

## Page 391

# SUBQ

## Subtract Quick

### Operation: 
Destination - Immediate Data → Destination

### Assembler Syntax:
SUBQ #\<data\>,\<ea\>

### Attributes:
Size = (Byte, Word, Long)

### Description:
Subtract the immediate data from the destination operand. The data range is from 1-8. The size of the operation may be specified to be byte, word, or long. Word and long operations are also allowed on the address registers and the condition codes are not affected. When subtracting from address registers, the entire destination address register is used, regardless of the operation size.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is zero. Cleared otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a borrow is generated. Cleared otherwise.
- **X** Set the same as the carry bit.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 1  | Data | 1 | Size | Effective Address Mode | Register |

### Instruction Fields:
- **Data field** — Three bits of immediate data, 0, 1-7 representing a range of 8, 1 to 7 respectively.
- **Size field** — Specifies the size of the operation:
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.
- **Effective Address field** — Specifies the destination location. Only data alterable addressing modes are allowed as shown:

---

## Page 392

# SUBQ

## Subtract Quick

### SUBQ

| Addr. Mode        | Mode | Register       |
|-------------------|------|----------------|
| Dn                | 000  | reg. number: Dn |
| An\*              | 001  | reg. number: An |
| (An)              | 010  | reg. number: An |
| (An)+             | 011  | reg. number: An |
| -(An)             | 100  | reg. number: An |
| (d16,An)          | 101  | reg. number: An |
| (d8,An,Xn)        | 110  | reg. number: An |
| (bd,An,Xn)        | 110  | reg. number: An |
| ([bd,An,Xn],od)   | 110  | reg. number: An |
| ([bd,An],Xn,od)   | 110  | reg. number: An |

\* Word and long only.

| Addr. Mode        | Mode | Register       |
|-------------------|------|----------------|
| (xxx).W           | 111  | 000            |
| (xxx).L           | 111  | 001            |
| #<data>           | —    | —              |
| (d16,PC)          | —    | —              |
| (d8,PC,Xn)        | —    | —              |
| (bd,PC,Xn)        | —    | —              |
| ([bd,PC,Xn],od)   | —    | —              |
| ([bd,PC],Xn,od)   | —    | —              |

---

## Page 393

# SUBX

## Subtract with Extend

### Operation: 
Destination − Source − X → Destination

### Assembler
SUBX Dx,Dy

### Syntax:
SUBX −(Ax), −(Ay)

### Attributes:
Size = (Byte, Word, Long)

### Description:
Subtract the source operand from the destination operand along with the extend bit and store the result in the destination location. The operands may be addressed in two different ways:

1. Data register to data register: The operands are contained in data registers specified in the instruction.
2. Memory to memory: The operands are contained in memory and addressed with the predecrement addressing mode using the address registers specified in the instruction.

The size of the operand may be specified to be byte, word, or long.

### Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

- **N** Set if the result is negative. Cleared otherwise.
- **Z** Set if the result is non-zero. Unchanged otherwise.
- **V** Set if an overflow is generated. Cleared otherwise.
- **C** Set if a carry is generated. Cleared otherwise.
- **X** Set the same as the carry bit.

**NOTE**

Normally the Z condition code bit is set via programming before the start of an operation. This allows successful tests for zero results upon completion of multiple-precision operations.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 0  | 1  | Register Dy/Ay | 1 | Size | 0 | 0 | R/M | Register Dx/Ax |

### Instruction Fields:

- **Register Dy/Ay field** — Specifies the destination register:
  - If R/M = 0, specifies a data register.
  - If R/M = 1, specifies an address register for the predecrement addressing mode.

- **Size field** — Specifies the size of the operation:
  - 00—byte operation.
  - 01—word operation.
  - 10—long operation.

---

## Page 394

# SUBX

## Subtract with Extend

**R/M field — Specifies the operand addressing mode:**
- 0 — The operation is data register to data register.
- 1 — The operation is memory to memory.

**Register Dx/Ax field — Specifies the source register:**
- If R/M = 0, specifies a data register.
- If R/M = 1, specifies an address register for the predecrement addressing mode.

---

## Page 395

# SWAP

## Swap Register Halves

**Operation:**  
Register [31:16] ⇔ Register [15:0]

**Assembler Syntax:**  
SWAP Dn

**Attributes:**  
Size = (Word)

**Description:**  
Exchange the 16-bit halves of a data register.

## Condition Codes:

| X | N | Z | V | C |
|---|---|---|---|---|
| — | * | * | 0 | 0 |

- **N**: Set if the most significant bit of the 32-bit result is set. Cleared otherwise.
- **Z**: Set if the 32-bit result is zero. Cleared otherwise.
- **V**: Always cleared.
- **C**: Always cleared.
- **X**: Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 1 | 0 | 0 | 0 | 0 | 0 | Register |

## Instruction Fields:

**Register field** — Specifies the data register to swap.

---

## Page 396

# TAS

## Test and Set an Operand

### Operation
Destination Tested → Condition Codes; 1 → bit 7 of Destination

### Assembler Syntax
TAS `<ea>`

### Attributes
Size = (Byte)

### Description
Test and set the byte operand addressed by the effective address field. The current value of the operand is tested and N and Z are set accordingly. The high order bit of the operand is set. The operation is indivisible (using a read-modify-write memory cycle) to allow synchronization of several processors.

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **N** Set if the most significant bit of the operand was set. Cleared otherwise.
- **Z** Set if the operand was zero. Cleared otherwise.
- **V** Always cleared.
- **C** Always cleared.
- **X** Not affected.

### Instruction Format
```
15 14 13 12 11 10 9  8  7  6  5  4  3  2  1  0
 0  1  0  0  1  0  1  0  1  1  Effective Address
                                         Mode    Register
```

### Instruction Fields
Effective Address field — Specifies the location of the tested operand. Only data alterable addressing modes are allowed as shown:

| Addr. Mode      | Mode | Register        | Addr. Mode        | Mode | Register    |
|-----------------|------|-----------------|-------------------|------|-------------|
| Dn              | 000  | reg. number:Dn  | (xxx).W           | 111  | 000         |
| An              | —    | —               | (xxx).L           | 111  | 001         |
| (An)            | 010  | reg. number:An  | # `<data>`        | —    | —           |
| (An)+           | 011  | reg. number:An  | (d16,PC)          | —    | —           |
| -(An)           | 100  | reg. number:An  | (d8,PC,Xn)        | —    | —           |
| (d16,An)        | 101  | reg. number:An  | (bd,PC,Xn)        | —    | —           |
| (d8,An,Xn)      | 110  | reg. number:An  | ([bd,PC,Xn],od)   | —    | —           |
| (bd,An,Xn)      | 110  | reg. number:An  | ([bd,PC],Xn,od)   | —    | —           |
| ([bd,An],Xn,od) | 110  | reg. number:An  |                   |      |             |
| ([bd,An,Xn],od) | 110  | reg. number:An  |                   |      |             |

B-163

---

## Page 397

# TRAP

## Trap

### Operation:
- SSP - 2 → SSP; Format/Offset → (SSP);
- SSP - 4 → SSP; PC → (SSP); SSP - 2 → SSP;
- SR → (SSP); Vector Address → PC

### Assembler Syntax:
TRAP #<vector>

### Attributes:
Unsized

### Description:
The processor initiates exception processing. The vector number is generated to reference the TRAP instruction exception vector specified by the low order four bits of the instruction. Sixteen TRAP instruction vectors (0-15) are available.

### Condition Codes:
Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 0 | 0 | 1 | 0 | 0 | Vector |

### Instruction Fields:
Vector field — Specifies which trap vector contains the new program counter to be loaded.

B-164

---

## Page 398

# TRAPcc

## Trap on Condition

### Operation

If cc then TRAP

### Assembler

TRAPcc

### Syntax

```
TRAPcc.W #<data>
TRAPcc.L #<data>
```

### Attributes

Size=(Word, Long)

### Description

If the selected condition is true, the processor initiates exception processing. The vector number is generated to reference the TRAPcc exception vector. The stacked program counter points to the next instruction. If the selected condition is not true, no operation is performed, and execution continues with the next instruction in sequence. The immediate data operand(s) is placed in the next word(s) following the operation word and is (are) available for user definition for use within the trap handler. “cc” may specify the following conditions.

| CC | Description  | Code | Flags   |
|----|--------------|------|---------|
| CS | carry set    | 0101 | C       |
| EQ | equal        | 0111 | Z       |
| F  | never true   | 0001 | 0       |
| GE | greater or equal | 1100 | N∙V+N∙V |
| GT | greater than | 1110 | N∙V∙Z+N∙V∙Z |
| HI | high         | 0010 | C∙Z     |
| LE | less or equal| 1111 | Z+N∙V+N∙V |

| LS | low or same  | 0011 | C+Z     |
| LT | less than    | 1101 | N∙V+N∙V |
| MI | minus        | 1011 | N       |
| NE | not equal    | 0110 | Z       |
| PL | plus         | 1010 | N       |
| T  | always true  | 0000 | 1       |
| VC | overflow clear | 1000 | V     |
| VS | overflow set | 1001 | V       |

### Condition Codes

Not affected.

### Instruction Format

```
15  14  13   12  11  10  9   8  7  6  5  4  3  2  1  0
0   1   0    1   Condition    1  1  1  1   Op-Mode

Optional Word
or Long Word
```

### Instruction Fields

- **Condition field** — One of sixteen conditions discussed previously.
- **Op-Mode field** — Selects the instruction form.
  - 010—Instruction is followed by one operand word.
  - 011—Instruction is followed by two operand words.
  - 100—Instruction has no following operand words.

B-165

---

## Page 399

# TRAPV

## Trap on Overflow

**Operation:**  
If V then TRAP

**Assembler Syntax:**  
TRAPV

**Attributes:**  
Unsized

**Description:**  
If the overflow condition is set, the processor initiates exception processing. The vector number is generated to reference the TRAPV exception vector. If the overflow condition is clear, no operation is performed and execution continues with the next instruction in sequence.

**Condition Codes:**  
Not affected.

## Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 1 | 1 | 0 |

---

## Page 400

# TST

## Test an Operand

### Operation
Destination Tested → Condition Codes

### Assembler Syntax
TST `<ea>`

### Attributes
Size = (Byte, Word, Long)

### Description
Compare the operand with zero. No results are saved; however, the condition codes are set according to results of the test. The size of the operation may be specified to be byte, word, or long.

### Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| — | * | * | 0 | 0 |

- **N**: Set if the operand is negative. Cleared otherwise.
- **Z**: Set if the operand is zero. Cleared otherwise.
- **V**: Always cleared.
- **C**: Always cleared.
- **X**: Not affected.

### Instruction Format

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 1 | 0 | Size | Effective Address Mode | Register |

### Instruction Fields
- **Size field** — Specifies the size of the operation:
  - `00` — byte operation.
  - `01` — word operation.
  - `10` — long operation.

- **Effective Address field** — Specifies the destination operand. If the operation size is word or long, all addressing modes are allowed. If the operation size is byte, only data addressing modes are allowed as shown:

#### Addressing Modes

| Addr. Mode | Mode | Register       | Addr. Mode    | Mode | Register       |
|------------|------|----------------|---------------|------|----------------|
| Dn         | 000  | reg. number: Dn| `(xxx).W`     | 111  | 000            |
| An         | —    | —              | `(xxx).L`     | 111  | 001            |
| (An)       | 010  | reg. number: An| `# <data>`    | —    | —              |
| (An)+      | 011  | reg. number: An| `(d16,PC)`    | —    | —              |
| -(An)      | 100  | reg. number: An| `(d8,PC,Xn)`  | —    | —              |
| (d16, An)  | 101  | reg. number: An|               | —    | —              |
| (d8, An, Xn) | 110 | reg. number: An| `(bd,PC,Xn)` | —    | —              |
| (bd, An, Xn) | 110 | reg. number: An| `([bd,PC,Xn],od)` | — | —              |
| ([bd, An, Xn], od) | 110 | reg. number: An | `([bd,PC],Xn,od)` | — | —          |

---

## Page 401

# UNLK

## Unlink

**Operation:**  
An → SP; (SP) → An; SP + 4 → SP

**Assembler Syntax:**  
UNLK An

**Attributes:**  
Unsized

**Description:**  
The stack pointer is loaded from the specified address register. The address register is then loaded with the long word pulled from the top of the stack.

**Condition Codes:**  
Not affected.

**Instruction Format:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 0 | 0 | 1 | 0 | 1 | 1 | 1 | Register |

**Instruction Fields:**  
Register field — Specifies the address register through which the unlinking is to be done.

---

## Page 402

# UNPK

## Unpack BCD

### Operation:

Source (Packed BCD) + adjustment → Destination (Unpacked BCD)

### Assembler

UNPACK  –(Ax), –(Ay),#<adjustment>  

### Syntax:

UNPK Dx,Dy,#<adjustment>

### Attributes:

Unsized

### Description:

In the unpack operation, two BCD digits within the byte source operand are separated into two bytes with the BCD digit residing in the lower nibble and 0 in the upper nibble. The adjustment is then added to this unpacked value without affecting the condition codes.

When both operands are data registers, the source register contents are unpacked, the extension word is added, and the result is placed in the destination register. The high word of the destination register is unaffected.

**Source:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| u  | u  | u  | u  | u  | u  | a | b | c | d | e | f | g | h |

**Intermediate Expansion:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | a  | b | c | d | 0 | 0 | 0 | 0 | e | f | g | h |

**Add Adjustment Word:**

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 16-Bit Extension |     |     |     |     |     |     |

### Destination:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| v  | v  | v  | v  | a' | b' | c'| d'| w | w | w | w | e'| f'| g'| h'|

When the addressing mode specified is predecrement, two BCD digits are extracted from a byte at the source address. After adding the extension word, two bytes are then written to the destination address.

**Source:**

| 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|---|---|---|---|---|---|---|---|
| a | b | c | d | e | f | g | h |  

(Ax)

B-169

---

## Page 403

# UNPK

## Unpack BCD

### Intermediate Expansion:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | a  | b  | c  | d | 0 | 0 | 0 | 0 | 0 | 0 | e | f | g | h |

### Add Adjustment Word:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |

#### 16-Bit Extension

### Destination:

| 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|---|---|---|---|---|---|---|---|
| v | v | v | v | a'| b'| c'| d'|

| w | w | w | w | e'| f'| g'| h'|

(Ay)

### Condition Codes:

Not affected.

### Instruction Format:

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 0  | 0  | Register Dy/Ay | 1 | 1 | 0 | 0 | 0 | R/M | Register Dx/Ax |

Adjustment

### Instruction Fields:

- **Register Dy/Ay field** — Specifies the destination register.
  - If R/M = 0, specifies a data register.
  - If R/M = 1, specifies an address register for the predecrement addressing mode.
- **R/M field** — Specifies the operand addressing mode.
  - 0—The operation is data register to data register.
  - 1—The operation is memory to memory.
- **Register Dx/Ax field** — Specifies the data register.
  - If R/M = 0, specifies a data register.
  - If R/M = 1, specifies an address register for the predecrement addressing mode.
- **Adjustment field** — Immediate data word which is added to the source operand.
  - Appropriate constants can be used to translate from BCD to ASCII or EBCDIC.

---

## Page 404

# Appendix C  
## Instruction Format Summary

This appendix provides a summary of the primary words in each instruction of the instruction set. The complete instruction definition consists of the primary words followed by the addressing mode operands such as immediate data fields, displacements, and index operands. Table C-1 is an operation code (opcode) map which illustrates how bits 15 through 12 are used to specify the operations. The first section groups the standard instructions according to the opcode map. Distinctions are made as to processor model support. Later processors support all earlier model instructions and addressing modes. The next section documents coprocessor instruction forms. The last shows coprocessor primitives which themselves are not instructions but are command formats used across the coprocessor interface.

### Table C-1. Operation Code Map

| Bits 15 through 12 | Operation                         |
|--------------------|-----------------------------------|
| 0000               | Bit Manipulation/MOVEP/Immediate  |
| 0001               | Move Byte                         |
| 0010               | Move Long                         |
| 0011               | Move Word                         |
| 0100               | Miscellaneous                     |
| 0101               | ADDQ/SUBQ/Scc/DBcc/TRAPcc         |
| 0110               | Bcc/BSR/BRA                       |
| 0111               | MOVEQ                             |
| 1000               | OR/DIV/SBCD                       |
| 1001               | SUB/SUBX                          |
| 1010               | (Unassigned, Reserved)            |
| 1011               | CMP/EOR                           |
| 1100               | AND/MUL/ABCD/EXG                  |
| 1101               | ADD/ADDX                          |
| 1110               | Shift/Rotate/Bit Field            |
| 1111               | Coprocessor Interface             |

---

## Page 405

# Table C-2. Effective Addressing Mode Categories

| Address Modes                             | Mode | Register | Data | Memory | Control | Alterable | Assembler Syntax      |
|-------------------------------------------|------|----------|------|--------|---------|-----------|-----------------------|
| Data Register Direct                      | 000  | reg. no. | X    |        |         | X         | Dn                    |
| Address Register Direct                   | 001  | reg. no. | —    |        |         | X         | An                    |
| Address Register Indirect                 | 010  | reg. no. | X    | X      | X       | X         | (An)                  |
| Address Register Indirect with Postincrement | 011  | reg. no. | X    | X      | X       | X         | (An)+                 |
| Address Register Indirect with Predecrement | 100  | reg. no. | X    | X      | X       | X         | -(An)                 |
| Address Register Indirect with Displacement | 101  | reg. no. | X    | X      | X       | X         | (d16,An)              |
| Address Register Indirect with Index (8-Bit Displacement) | 110  | reg. no. | X    | X      | X       | X         | (d8,An,Xn)            |
| Address Register Indirect with Index (Base Displacement) | 110  | reg. no. | X    | X      | X       | X         | ([bd,An,Xn])          |
| Memory Indirect Post-Indexed              | 110  | reg. no. | X    | X      | X       | X         | ([bd,An,Xn],od)       |
| Memory Indirect Pre-Indexed               | 110  | reg. no. | X    | X      | X       | X         | ([bd,An],Xn,od)       |
| Absolute Short                            | 111  | 000      | X    | X      | X       |           | (xxx).W               |
| Absolute Long                             | 111  | 001      | X    | X      | X       | X         | (xxx).L               |
| Program Counter Indirect with Displacement | 111  | 101      | X    | X      | X       |           | (d16,PC)              |
| Program Counter Indirect with Index (8-Bit Displacement) | 111  | 011      | X    | X      | X       |           | (d8,PC,Xn)            |
| Program Counter Indirect with Index (Base Displacement) | 111  | 011      | X    | X      | X       |           | ([bd,PC,Xn])          |
| PC Memory Indirect                        | 111  | 011      | X    | X      | X       |           | ([bd,PC],Xn,od)       |
| PC Memory Indirect Pre-Indexed            | 111  | 011      | X    | X      | X       |           | ([bd,PC,Xn],od)       |
| Immediate                                 | 111  | 100      | X    | X      | —       |           | #<data>               |

# Table C-3. Conditional Tests

| Mnemonic | Condition       | Encoding | Test       |
|----------|-----------------|----------|------------|
| T*       | True            | 0000     | 1          |
| F*       | False           | 0001     | 0          |
| HI       | High            | 0010     | C>Z        |
| LS       | Low or Same     | 0011     | C+Z        |
| CC(HS)   | Carry Clear     | 0100     | C          |
| CS(LO)   | Carry Set       | 0101     | C          |
| NE       | Not Equal       | 0110     | Z          |
| EQ       | Equal           | 0111     | Z          |
| VC       | Overflow Clear  | 1000     | V          |
| VS       | Overflow Set    | 1001     | V          |
| PL       | Plus            | 1010     | N          |
| MI       | Minus           | 1011     | N          |
| GE       | Greater or Equal| 1100     | N•V+N•V    |
| LT       | Less Than       | 1101     | N•V+N•V    |
| GT       | Greater Than    | 1110     | N•V•Z+N•V•Z|
| LE       | Less or Equal   | 1111     | Z+N•V+N•V  |

---

## Page 406

# STANDARD INSTRUCTIONS

## OR Immediate

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0  
---------------------------------------------
0   0   0   0   0   0   0   0  Size Effective Address
                               Mode   Register
```
Size field: 00 = byte  01 = word  10 = long

## OR Immediate to CCR

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0  
---------------------------------------------
0   0   0   0   0   0   0   0   0   0   0   1  1  1  0  0  
0   0   0   0   0   0   0   0  Byte Data
```

## OR Immediate to SR

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0  
---------------------------------------------
0   0   0   0   0   0   0   0   0   0   1   1  1  1  0  0  
-Word Data
```

## CMP2 (MC68020)

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0  
---------------------------------------------
0   0   0   0   0   0  Size   0  1  1 Effectve Address
                                Mode  Register
 A/D Register 0   0   0   0   0   0  0  0  0  0  0  0
```
Size field: 00 = byte  01 = word  10 = long

## CHK2 (MC68020)

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0  
---------------------------------------------
0   0   0   0   0   0  Size   0  1  *1 Effective Address
                           Mode Register
 A/D Register 1   0   0   0   0   0   0   0  0  0  0  0  0  0  0  0  
```
Size field: 00 = byte  01 = word  10 = long

## Dynamic Bit

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0  
---------------------------------------------
0   0   0   0  Data  Register  1  Type  Effective Address
                           Mode  Register
```
Type field: 00 = TST   10 = CLR  
01 = CHG   11 = SET

C-3

---

## Page 407

# MOVEP

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | Data Register | Op-Mode | 0 | 0 | 1 | Address Register |

Op-Mode field:
- 100 = transfer word from memory to register
- 101 = transfer long from memory to register
- 110 = transfer word from register to memory
- 111 = transfer long from register to memory

# AND Immediate

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 1  | 0 | Size | Effective Address | Mode | Register |

Size field:
- 00 = byte
- 01 = word
- 10 = long

# AND Immediate to CCR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 0  | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 1 | 1 | 1 | 1 | 0 | 0 |

# AND Immediate to SR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 0  | 1  | 0 | 0 | 1 | 1 | 1 | 1 | 1 | 0 | 0 |

# SUB Immediate

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 0  | 0 | Size | Effective Address | Mode | Register |

Size field:
- 00 = byte
- 01 = word
- 10 = long

# ADD Immediate

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 1  | 0 | Size | Effective Address | Mode | Register |

Size field:
- 00 = byte
- 01 = word
- 10 = long

---

## Page 408

# RTM (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | 0 | 0 | 0 | 0 | 1 | 1 | 0 | 1 | 1 | 1 | 0 | 0 | D/A | Register |

# CALLM (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | 0 | 0 | 0 | 0 | 1 | 1 | 0 | 1 | 1 | Effective Address |
| 0 | 0 | 0 | 0 | 0 | 0 | Mode | Register |
| Argument Count |

# CAS (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | 0 | 0 | 0 | 1 | Size | 0 | 1 | 1 | Mode | Register |
| 0 | 0 | 0 | 0 | 0 | 0 | Du | 0 | 0 | 0 | Dc |

Size field: 01 = byte 10 = word 11 = long

# CAS2 (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | 0 | 0 | 0 | 1 | Size | 0 | 1 | 1 | 1 | 1 | 1 | 1 | 0 | 0 |
| D/A | Register 1 | 0 | 0 | 0 | Du1 | 0 | 0 | 0 | Dc1 |
| D/A | Register 2 | 0 | 0 | 0 | Du2 | 0 | 0 | 0 | Dc2 |

Size field: 01 = byte 10 = word 11 = long

# Static Bit

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 | 0 | Type | Effective Address |
| Mode | Register |

Type field: 00 = TST 10 = CLR  
01 = CHG 11 = SET

# EOR Immediate

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0 | 0 | 0 | 0 | 1 | 0 | 1 | 0 | Size | Effective Address |
| Mode | Register |

Size field: 00 = byte 01 = word 10 = long

---

## Page 409

# EOR Immediate to CCR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 0  | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 1 | 0 | 0 |
| 0  | 0  | 0  | 0  | 0  | 0  | 0 | 0 |                               |

Byte Data

# EOR Immediate to SR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 0  | 1 | 0 | 0 | 1 | 1 | 1 | 1 | 1 | 0 | 0 |

Word Data

# CMP Immediate

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 0  | 1  | 1  | 1 | 0 | Size | Mode | Register |

Size field: 00 = byte 01 = word 10 = long

# MOVES

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 1  | 1  | 1  | 0 | Size | Effective Address |

A/D | Register | dr | 0  0  0  0  0  0  0  0

dr field: 0 = EA to register
1 = register to EA

# MOVE Byte

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 0  | 1  | Register | Mode | Mode | Register |

Note register and mode locations

# MOVEA Long

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 1  | 0  | Destination | 0  | 0  | 1  | Mode | Register |

C-6

---

## Page 410

# MOVE Long

| 15 | 14 | 13 | 12 | 11 | 10      | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|---------|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 1  | 0  | Destination | 6 | 5 | 4 | 3 | Mode | 2 | 1 | 0 | Register |

Note register and mode locations

# MOVEA Word

| 15 | 14 | 13 | 12 | 11      | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|---------|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 1  | 1  | Destination | 0  | 0 | 1 | Mode | 6 | 5 | 4 | 3 | 2 | 1 | Source |
| Register |

# MOVE Word

| 15 | 14 | 13 | 12 | 11      | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|---------|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 0  | 1  | 1  | Register | 6  | 5 | 4 | 3 | Mode | 2 | 1 | 0 | Destination | Source |

Note register and mode locations

# NEGX

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 0  | Size | Mode | 6 | 5 | 4 | 3 | 2 | 1 | 0 | Effective Address |

Size field: 00 = byte 01 = word 10 = long

# MOVE from SR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 0  | 0  | 0 | 0 | 0 | 1 | 1 | Mode | 6 | 5 | Register | Effective Address |

# CHK

| 15 | 14 | 13 | 12 | 11  | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|-----|-----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | Data | Register | Size | 0 | Mode | 6 | 5 | 4 | 3 | 2 | 1 | 0 | Effective Address |

Size field: 10 = Longword (MC68020) 11 = Word

C-7

---

## Page 411

# LEA

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  |    |    |   |   | 1 | 1 | 1 |   |   |   |   |   |

| Address          | Effective Address |
|------------------|-------------------|
| Register         | Mode              | Register |

# CLR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 0  | 1 | 0 |   |   |   |   |   |   |   |   |

| Size            | Effective Address |
|-----------------|-------------------|
| Size            | Mode              | Register |

Size field: 00 = byte  01 = word  10 = long

# MOVE from CCR (MC68010)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 0  | 1 | 0 | 1 | 1 |   |   |   |   |   |   |

| Effective Address |
|-------------------|
| Mode              | Register |

# NEG

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 0  | 1 | 0 | 0 | 0 |   |   |   |   |   |   |

| Size            | Effective Address |
|-----------------|-------------------|
| Size            | Mode              | Register |

Size field: 00 = byte  01 = word  10 = long

# MOVE to CCR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 0 | 0 | 1 | 1 |   |   |   |   |   |   |

| Effective Address |
|-------------------|
| Mode              | Register |

# NOT

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 0 |   |   |   |   |   |   |   |   |

| Size            | Effective Address |
|-----------------|-------------------|
| Size            | Mode              | Register |

Size field: 00 = byte  01 = word  10 = long

# MOVE to SR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 0 | 1 | 1 |   |   |   |   |   |   |

| Effective Address |
|-------------------|
| Mode              | Register |


C-8

---

## Page 412

# NBCD

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 |   |   |   |   |   |   |

| Effective Address | Mode | Register |
|-------------------|------|----------|

# LINK Longword (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 1 |   |   |

| Data             | Register                   |
|------------------|----------------------------|
| High-Order Displacement |                            |
| Low-Order Displacement  |                            |

# SWAP

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 |   |   |

| Data | Register |
|------|----------|

# BKPT (MC68010)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 1 |   |

| Vector |
|--------|

# PEA

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 | 0 | 1 |   |   |   |   |

| Effective Address | Mode | Register |
|-------------------|------|----------|

# EXT/EXTB (EXTB-MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 0 |   |   |   |   |   |   |

| Data             | Register   |
|------------------|------------|
| Type             |            |

Type Field: 010 = Extend Word  011 = Extend Long  111 = Extend Byte Long - (MC68020)

# MOVEM Registers to EA

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 0 | 0 | 0 | 1 | Sz|   |   |   |   |   |

| Effective Address | Mode | Register |
|-------------------|------|----------|

Sz field: 0 = word transfer  1 = long transfer

---

## Page 413

# TST

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 1  | 0  | Size   | Effective Address     |
|    |    |    |    |    |    |    |    | Mode   | Register              |

Size field: 00 = byte 01 = word 10 = long

# TAS

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 1  | 0  | 1  | 1  | Effective Address   |
|    |    |    |    |    |    |    |    | Mode   | Register              |

# ILLEGAL

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|----|----|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 0  | 1  | 0  | 1  | 1  | 1 | 1 | 1 | 1 | 0 | 0 |

# MULS/MULU Long (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 0  | 0  | 0 | 0 | Effective Address    |
| 0  | DI | Type   | Size | 0  | 0  | 0 | 0 | 0 | 0 | Mode  | Register |
|    |    |        |      |    |    |   |   |   |   |    | Dh   |

Type Field: 0 = MULU  
1 = MULS  

Size Field: 0 = Longword Product  
1 = Quadword Product  

# DIVS/DIVU Long (MC68020)  
DIVUL/DIVSL (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 0  | 0  | 0 | 1 | Effective Address    |
| 0  | Dq | Type   | Size | 0  | 0  | 0 | 0 | 0 | 0 | Mode  | Register |
|    |    |        |      |    |    |   |   |   |   |    | Dr   |

Type Field: 0 = DIVU  
1 = DIVS  

Size Field: 0 = Longword Dividend  
1 = Quadword Dividend  

# MOVEM EA to Registers

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1  | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|----|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 0  | 0  | 1 | Sz     | Effective Address |
|    |    |    |    |    |    |    |    |   | Mode   | Register          |

Sz field: 0 = word transfer 1 = long transfer

---

## Page 414

# TRAP

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 0 | 0 |   |   |   |   |

Vector

# LINK WORD

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 0 | 1 | 0 |   |   |   |

Address Register

# UNLK

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 0 | 1 | 1 |   |   |   |

Address Register

# MOVE to USP

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 1 | 0 | 0 |   |   |   |

Address Register

# MOVE from USP

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 0 | 1 | 0 | 1 |   |   |

Address Register

# RESET

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 0 | 0 |

# NOP

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 1  | 1  | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 0 | 1 |

---

## Page 415

# STOP
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 1 | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 0 |

# RTE
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 1 | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 1 |

# RTD (MC68010)
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 1 | 1 | 0 | 0 | 0 | 1 | 0 | 0 | 0 |

# RTS
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 1 | 1 | 0 | 0 | 0 | 1 | 0 | 1 | 1 |

# TRAPV
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 1 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 |

# RTR
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 1 | 1 | 0 | 0 | 1 | 1 | 0 | 1 | 1 |

# MOVEC (MC68010)
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 | dr |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|----|
| 0  | 1  | 0  | 0  | 0  | 1  | 1 | 1 | 1 | 0 | 0 | 1 | 1 | 0 | 1 | 1 | dr |

| A/D | Register | Control Register |
|-----|----------|------------------|
|     |          |                  |

dr field: 0 = control register to general register  
1 = general register to control register  

Control Register field: $000 = SFC  
$001 = DFC  
$002 = CACR (MC68020)  
$800 = USP  
$801 = VBR  
$802 = CAAR (MC68020)  
$803 = MSP (MC68020)  
$804 = ISP (MC68020)

---

## Page 416

# JSR

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| 0  | 1  | 0  | 0  | 1  | 1  | 1  | 0  | 1  | 0  | Effective Address | Mode | Register |

# JMP

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| 0  | 1  | 0  | 0  | 1  | 1  | 1  | 1  | 0  | 1  | 1  | Effective Address | Mode | Register |

# ADDQ

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| 0  | 1  | 0  | 1  | Data | 0  | Size | Effective Address | Mode | Register |

Data field: Three bits of immediate data, 0, 1-7 representing a range of 8, 1 to 7 respectively.  
Size field: 00 = byte  01 = word  10 = long

# Scc

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| 0  | 1  | 0  | 1  | Condition | 1  | 1  | Effective Address | Mode | Register |

# DBcc

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| 0  | 1  | 0  | 1  | Condition | 1  | 1  | 0  | 0  | 1  | Data | Register |

# TRAPcc (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9  | 8  | 7  | 6  | 5  | 4  | 3  | 2  | 1  | 0  |
|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|----|
| 0  | 1  | 0  | 1  | Condition | 1  | 1  | 1  | 1  | 1  | Operand | Mode |

Mode Field: 010 = Word Operand  011 = Longword Operand  100 = No Operand

C-13

---

## Page 417

# SUBQ

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 0  | 1  | Data | 1 | Size | Effective Address |

|          | Mode | Register |
|----------|------|----------|

Data field: Three bits of immediate data, 0, 1-7 representing a range of 8, 1 to 7 respectively.  
Size field: 00 = byte 01 = word 10 = long

# Bcc

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 1  | 0  | Condition | 8-Bit Displacement |

| 16-Bit Displacement if 8-Bit Displacement = $00 |
|-------------------------------------------------|
| 32-Bit Displacement if 8-Bit Displacement = $FF |

# BRA

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 1  | 0  | 0  | 0  | 0 | 0 | 0 | 0 | 8-Bit Displacement |

| 16-Bit Displacement if 8-Bit Displacement = $00 |
|-------------------------------------------------|
| 32-Bit Displacement if 8-Bit Displacement = $FF |

# BSR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 1  | 0  | 0  | 0  | 0 | 0 | 0 | 1 | 8-Bit Displacement |

| 16-Bit Displacement if 8-Bit Displacement = $00 |
|-------------------------------------------------|
| 32-Bit Displacement if 8-Bit Displacement = $FF |

# MOVEQ

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | 1  | 1  | 1  | Register | 0 | Data |

Data field: Data is sign extended to a long operand and all 32 bits are transferred to the data register.

# OR

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 0  | 0  | 0  | Data | Op-Mode | Effective Address |

|          | Mode | Register |
|----------|------|----------|

Op-Mode field: 

| Byte | Word | Long     | Operation                               |
|------|------|----------|-----------------------------------------|
| 000  | 001  | 010      | (<ea>)⟶<(Dn)>➝<Dn>                     |
| 100  | 101  | 110      | (<Dn>)⟶<(ea>)➝<ea>                     |

---

## Page 418

# DIVU/DIVS Word

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
| 1 | 0 | 0 | 0 | Data Register | Type | 1 | 1 | Effective Address | Mode | Register |
```

Type field: 0 = DIVU  1 = DIVS  

# SBCD

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
| 1 | 0 | 0 | 0 | Destination Register* | 1 | 0 | 0 | 0 | 0 | R/M | Source Register* |
```

R/M field: 0 = data register to data register  
1 = memory to memory  

\* If R/M = 0, specifies a data register  
If R/M = 1, specifies an address register for the predecrement addressing mode.  

# PACK (MC68020)

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
| 1 | 0 | 0 | 0 | Destination Register* | 1 | 0 | 1 | 0 | 0 | R/M | Source Register* |
```

16-Bit Extension: Adjustment  

R/M field: 0 = data register to data register  
1 = memory to memory  

\* If R/M = 0, specifies a data register
If R/M = 1, specifies an address register for the predecrement addressing mode.  

# UNPK (MC68020)

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
| 1 | 0 | 0 | 0 | Destination Register* | 1 | 1 | 0 | 0 | 0 | R/M | Source Register* |
```

R/M field: 0 = data register to data register  
1 = memory to memory  

\* If R/M = 0, specifies a data register  
If R/M = 1, specifies an address register for the predecrement addressing mode.  

# SUB

```
15  14  13  12  11  10  9  8  7  6  5  4  3  2  1  0
| 1 | 0 | 0 | 1 | Data Register | Op-Mode | Effective Address | Mode | Register |
```

Op-mode field:

|        | Byte | Word | Long |
|--------|------|------|------|
| 000    | 001  | 010  |      |

Operation:

|             |                   |                   |
|-------------|-------------------|-------------------|
| <(ea)> ->   | (<Dn>) -> <Dn>    |                   |
| <(Dn)> ->   | (<ea>) -> <ea>    |                   |  

C-15

---

## Page 419

# SUBA

```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
1 0 0 1 Data Op-Mode Effective Address
       Register           Mode     Register
```

| Op-Mode field: | Word | Long | Operation             |
|----------------|------|------|-----------------------|
|                | 011  | 111  | (<ea>)-(<An>)-><An>   |

# SUBX

```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
1 0 0 1 Destination 1 Size 0 0 R/M Source
       Register*                      Register*
```

Size field: 00 = byte 01 = word 10 = long  
R/M field: 0 = data register to data register 1 = memory to memory  
\* If R/M = 0, specifies a data register  
If R/M = 1, specifies an address register for the predecrement addressing mode.

# CMP

```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
1 0 1 1 Data Op-Mode Effective Address
       Register           Mode     Register
```

| Op-Mode field: | Byte | Word | Long | Operation             |
|----------------|------|------|------|-----------------------|
|                | 000  | 001  | 010  | (<Dn>)-(<ea>)         |

# CMPA

```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
1 0 1 1 Data Op-Mode Effective Address
       Register           Mode     Register
```

| Op-Mode field: | Word | Long | Operation               |
|----------------|------|------|-------------------------|
|                | 011  | 111  | (<An>)-(<ea>)           |

# EOR

```
15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 0
1 0 1 1 Data Op-Mode Effective Address
       Register           Mode     Register
```

| Op-Mode field: | Byte | Word | Long | Operation               |
|----------------|------|------|------|-------------------------|
|                | 100  | 101  | 110  | (<ea>) ⊕ (<Dn>)-><ea>   |

---

## Page 420

# CMPM

| 15   | 14 | 13 | 12 | 11       | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0       |
|------|----|----|----|----------|----|----|----|---|---|---|---|---|---|---|---------|
| 1    | 0  | 1  | 1  | Destination Register | 1  | Size | 0 | 0 | 1 | Source Register |

Size field: 00 = byte  01 = word  10 = long

# AND

| 15   | 14 | 13 | 12 | 11  | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0       |
|------|----|----|----|-----|----|----|----|---|---|---|---|---|---|---|---------|
| 1    | 1  | 0  | 0  | Data Register | Op-Mode | Effective Address Mode | Register |

Op-Mode field:

| Byte | Word | Long |
|------|------|------|
| 000  | 001  | 010  |
| 100  | 101  | 110  |

Operation:

```
(<ea>)M(<Dn>) -> <Dn>
(<Dn>)A(<ea>) -> <ea>
```

# MULU Word MULS Word

| 15   | 14 | 13 | 12 | 11  | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0       |
|------|----|----|----|-----|----|----|----|---|---|---|---|---|---|---|---------|
| 1    | 1  | 0  | 0  | Data Register | 0 | 1 | Type | Mode | Register |

Type field: 0 = MULU  1 = MULS

# ABCD

| 15   | 14 | 13 | 12 | 11       | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0    |
|------|----|----|----|----------|----|----|----|---|---|---|---|---|---|---|------|
| 1    | 1  | 0  | 0  | Destination Register* | 1  | 0  | 0  | 0 | 0 | R/M | Source Register* |

RM field: 0 = data register to data register  
1 = memory to memory  
*If R/M = 0, specifies a data register  
If R/M = 1, specifies an address register for the predecrement addressing mode.

# EXG Data Registers

| 15   | 14 | 13 | 12 | 11  | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0       |
|------|----|----|----|-----|----|----|----|---|---|---|---|---|---|---|---------|
| 1    | 1  | 0  | 0  | Data Register | 1  | 0  | 1  | 0 | 0 | 0 | 0 | Data Register |

# EXG Address Registers

| 15   | 14 | 13 | 12 | 11         | 10 | 9  | 8  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0         |
|------|----|----|----|------------|----|----|----|---|---|---|---|---|---|---|-----------|
| 1    | 1  | 0  | 0  | Address Register | 1  | 0  | 1  | 0 | 0 | 0 | 1 | Address Register |  

C-17

---

## Page 421

# EXG Data Register and Address Register

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 0  | Data Register | 1  | 1  | 0  | 0  | 0  | 1  | Address Register |

# ADD

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 1  | Data Register | Op-Mode | Effective Address Mode Register |

Op-Mode field:

| Byte | Word | Long |
|------|------|------|
| 000  | 001  | 010  |

Operation:

| 010 	              | (<ea>)+(<Dn>)→<Dn> |
|--------------------|------------------------|
| 110	              | (<Dn>)+(<ea>)→<ea>    |

# ADDA

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 1  | Address Register | Op-Mode | Effective Address Mode Register |

Op-Mode field:

| Word | Long |
|------|------|
| 011  | 111  |

Operation:

| (<ea>)+(<An>)→<An> |

# ADDX

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 0  | 1  | Destination Register* | 1 | Size | 0 | 0 | R/M | Source Register* |

- Size field: 00 = byte 01 = word 10 = long
- R/M field: 0 = data register to data register 1 = memory to memory
- *If R/M = 0, specifies a data register
- *If R/M = 1, specifies an address register for the predecrement addressing mode.

# SHIFT/ROTATE — Register

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 0  | Count/ Register | dr | Size | i/r | Type | Data Register |

- Count/Register field: If i/r field = 0, specifies shift count. If i/r field = 1, specifies a data register that contains the shift count.
- dr field: 0 = right 1 = left
- Size field: 00 = byte 01 = word 10 = long
- i/r field: 0 = immediate shift count 1 = register shift count
- Type field: 00 = arithmetic shift 10 = rotate with extend
             01 = logical shift 11 = rotate

---

## Page 422

# SHIFT/ROTATE — Memory

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1 | 1 | 1 | 0 | 0 | Type | dr | 1 | 1 | Mode | Register |

Type field: 00 = arithmetic shift 01 = logical shift 10 = rotate with extend 11 = rotate  
dr field: 0 = right 1 = left

# Bit Field (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1 | 1 | 1 | 0 | 1 | Type | 1 | 1 | Effective Address |
| 0 | Register | Do | Offset | D\(_w\) | Width | Mode | Register |

Type Field: 000 = BFTST 100 = BFCLR  
001 = BFEXTU 101 = BFFFO  
010 = BFCHG 110 = BFSET  
011 = BFEXTS 111 = BFINS  

Register Field is 000 for BFTST, BFCHG, BFCLR, and BFSET  
Do field: 0 = Offset is Immediate 1 = Offset is Data Register  
D\(_w\) field: 0 = Width is Immediate 1 = Width is Data Register

---

## Page 423

# COPROCESSOR INSTRUCTIONS

## cpGEN (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0 | 0 | 0 | Effective Address | Mode | Register |

Coprocessor Dependent Command Word

## cpScc (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0 | 0 | 1 | Effective Address | Mode | Register |
| 0  | 0  | 0  | 0  | 0     | 0 | 0 | 0 | 0                  | 0    | 0        |

Coprocessor Condition

## cpDBcc (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0 | 0 | 1 | 0 | 0 | 1 | Register |
| 0  | 0  | 0  | 0  | 0     | 0 | 0 | 0 | 0 | 0 | 0 | 0        |

Displacement

Coprocessor Condition

## cpTRAPcc (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0 | 0 | 1 | 1 | 1 | 1 | 1 | Mode |
| 0  | 0  | 0  | 0  | 0     | 0 | 0 | 0 | 0 | 0 | 0 | 0        |

Operand

Mode field: 010 = Word Operand  011 = Longword Operand  100 = No Displacement

## cpBcc (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | 1  | 1  | 1  | Cp-Id | 0 | 1 | S | z | Coprocessor Condition |

Displacement

Size field: 0 = Word Displacement  1 = Longword Displacement

C-20

---

## Page 424

# cpSAVE (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 |  9 |  8 |  7 |  6 |  5 |  4 |  3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|----|----|----|----|----|---|---|---|
|  1 |  1 |  1 |  1 | Cp-Id |  1 |  0 |  0 |           Effective Address        |
|                      |  Mode  | Register |

# cpRESTORE (MC68020)

| 15 | 14 | 13 | 12 | 11 | 10 |  9 |  8 |  7 |  6 |  5 |  4 |  3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|----|----|----|----|----|---|---|---|
|  1 |  1 |  1 |  1 | Cp-Id |  1 |  0 |  1 |           Effective Address        |
|                      |  Mode  | Register |

C-21

---

## Page 425

# COPROCESSOR PRIMITIVES (MC68020)

## BUSY

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 1  | PC | 1  | 0  | 0  | 1  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

## TRANSFER MULTIPLE COPROCESSOR REGISTERS

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0  | 0  | 0  | 0 | 1 |   |   |   |   |   |   |   | Length |

## TRANSFER STATUS REGISTER AND SCANPC

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7  | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|----|---|---|---|---|---|---|---|
| CA | PC | dr | 0  | 0  | 0  | 1 | SP | 0  | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

## SUPERVISOR CHECK

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 0  | 1  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

## TAKE ADDRESS AND TRANSFER DATA

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0  | 0  | 1  | 1 |   |   |   |   |   |   |   |   | Length |

## TRANSFER MULTIPLE MAIN PROCESSOR REGISTERS

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0  | 0  | 0  | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

## TRANSFER OPERATION WORD

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 0  | 1  | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

## NULL

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6  | 5 | 4 | 3 | 2 | 1  | 0  |
|----|----|----|----|----|----|---|---|---|----|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 1  | 0  | 0 | 0 | 1 | 1A | 0 | 0 | 0 | 0 | PF | TF |

---

## Page 426

# EVALUATE EFFECTIVE ADDRESS AND TRANSFER ADDRESS

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 1  | 0  | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

# TRANSFER SINGLE MAIN PROCESSOR REGISTER

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0  | 1  | 1  | 0 | 0 | 0 | 0 | 0 | 0 | 0 | D/A | Register |

# TRANSFER MAIN PROCESSOR CONTROL REGISTER

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 0  | 1  | 1  | 0 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

# TRANSFER TO/FROM TOP OF STACK

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 1  | 1  | 1  | 1 | 0 |   |   |   |   |   | Length |

# TRANSFER INSTRUCTION STREAM

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | 0  | 0  | 1  | 1  | 1 | 1 |   |   |   |   |   | Length |

# EVALUATE EFFECTIVE ADDRESS AND TRANSFER DATA

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| CA | PC | dr | 1  | 0  |    | Valid EA |   |   |   |   |   | Length |

# TAKE PRE-INSTRUCTION EXCEPTION

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | PC | 0  | 1  | 1  | 1  | 0 | 0 |   |   |   |   |   | Vector Offset |

# TAKE MID-INSTRUCTION EXCEPTION

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | PC | 0  | 1  | 1  | 1  | 0 | 1 |   |   |   |   |   | Vector Offset |

---

## Page 427

# Take Post-Instruction Exception

| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
| 0  | PC | 0  | 1  | 1  | 1  | 1 | 1 | 0 |   |   |   |   |   |   |   |

Vector Offset

# Write to Previously Evaluated Effective Address

| CA | PC | 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
|----|----|----|----|----|----|----|----|---|---|---|---|---|---|---|---|---|---|
|    |    | 1  | 0  | 0  | 0  | 0  | 0  | 0 | 0 |   |   |   |   |   |   |   |   |

Length

C-24

---

## Page 428

# APPENDIX D  
## ADVANCED TOPICS

This appendix provides information on the following advanced topics:  
- Module Support  
- Access Levels  
- Extension Words  
- CAS/CAS2 for Systems Programmers  

### D.1 MODULE SUPPORT

The MC68020 includes support for modules with the call module (CALLM) and return from module (RTM) instructions. The CALLM instruction references a module descriptor. This descriptor contains control information for entry into the called module. The CALLM instruction creates a module stack frame and stores the current module state in that frame and loads a new module state from the referenced descriptor. The RTM instruction recovers the previous module state from the stack frame and returns to the calling module.

The module interface facilitates finer resolution of access control by external hardware. Although the MC68020 does not interpret the access control information, it does communicate with external hardware when the access control is to be changed, and relies on the external hardware to verify that the changes are legal.

#### D.1.1 Module Descriptor

Figure D-1 illustrates the format of the module descriptor. The first long word contains control information used during the execution of the CALLM instruction. The remaining locations contain data which may be loaded into processor registers by the CALLM instruction.

The Opt field specifies how arguments are to be passed to the called module; the MC68020 recognizes only the options of 000 and 100, all others cause a format exception. The 000 option indicates that the called module expects to find arguments from the calling module on the stack just below the module stack frame. In cases where there is a change of stack pointer during the call, the MC68020 will copy the arguments from the old stack to the new stack. The 100 option indicates that the called module will access the arguments from the calling module through an indirect pointer in the stack of the calling module. Hence, the arguments are not copied, but the MC68020 puts the value of the stack pointer from the calling module in the module stack frame.

---

D-1

---

## Page 429

# Figure D-1. Module Descriptor Format

|            |            |                        | (Reserved, Must be Zero) |
|------------|------------|------------------------|--------------------------|
| 31         | 28         | 23                     | 15                       |
| Base       | Opt        | Type                   | Access Level             |
| +$04       |            | Module Entry Word Pointer |                           |
| +$08       |            | Module Data Area Pointer  |                           |
| +$0C       |            | Module Stack Pointer (Optional) |                     |
| +$10       |            | Additional User-Defined Information |                |

The Type field specifies the type of the descriptor; the MC68020 only recognizes descriptors of type $00 and $01, all others cause a format exception. The $00 type descriptor defines a module for which there is no change in access rights, and the called module builds its stack frame on top of the stack used by the calling module. The $01 type descriptor defines a module for which there may be a change in access rights, such a called module may have a separate stack area from that of the calling module.

The access level field is used only with the type $01 descriptor, and is passed to external hardware to change the access control.

The module entry word pointer specifies the entry address of the called module. The first word at the entry address (see Figure D-2) specifies the register to be saved in the module stack frame and then loaded with the module descriptor data area pointer; the first instruction of the module starts with the next word. The module descriptor data area pointer field contains the address of the called module data area.

If the access change requires a change of stack pointer, the old value is saved in the module stack frame, and the new value is taken from the module descriptor stack pointer field. Any further information in the module descriptor is user defined.

# Figure D-2. Module Entry Word

| D/A  | Register | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
|------|----------|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 15   | 14       | 13| 12| 11| 10| 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
| Operation Word of First Instruction                                               |

All module descriptor types $10-$1F are reserved for user definition and cause a format error exception. This provides the user with a means of disabling any module by setting a single bit in its descriptor, without loss of any descriptor information.

If the called module does not wish the module data area pointer to be loaded into a register, the module entry word can select register A7, and the loaded value will be overwritten with the correct stack pointer value after the module stack frame is created and filled.

---

## Page 430

# D.1.2 Module Stack Frame

Figure D-3 illustrates the format of the module stack frame. This frame is constructed by the CALLM instruction, and is removed by the RTM instruction. The first and second long words contain control information passed by the CALLM instruction to the RTM instruction. The module descriptor pointer contains the address of the descriptor used during the module call. All other locations contain information to be restored on return to the calling module.

```
  15          12             7             0
+--------------------------------------------------+
|                  Opt                  | Saved Access Level |
| 0  0  0  0  0  0  0  0  0 | Condition Codes   |
|                  0  0  0  0  0  0  0  0  0 | Argument Count    |
+--------------------------------------------------+
|                                                  (Reserved)                                                  |
+--------------------------------------------------+
|                                           Module Descriptor Pointer                              |
+--------------------------------------------------+
|                                                Saved Program Counter                                |
+--------------------------------------------------+
|                                          Saved Module Data Area Pointer                      |
+--------------------------------------------------+
|                                                 Saved Stack Pointer                                    |
+--------------------------------------------------+
|                                           Arguments (Optional)                                      |
```

**Figure D-3. Module Call Stack Frame**

The program counter is the saved address of the instruction following the CALLM instruction. The Opt and Type fields specify the argument options and type of module stack frame, and are copied to the frame from the module descriptor by the CALLM instruction; the RTM instruction will cause a format error if the Opt and Type fields do not have recognizable values. The access level is the saved access control information, which is saved from external hardware by the CALLM instruction and restored by the RTM instruction. The argument count field is set by the CALLM instruction, and is used by the RTM instruction to remove arguments from the stack of the calling module. The contents of the CCR are saved by the CALLM instruction and restored by the RTM instruction. The saved stack pointer field contains the value of the stack pointer when the CALLM instruction started execution, and that value is restored by RTM. The saved module data pointer field contains the saved value of the module data area pointer register from the calling module.

# D.2 ACCESS LEVELS

The MC68020 module mechanism supports a finer level of access control beyond the distinction between user and supervisor modes. The module mechanism allows a module with limited access rights to call a module with greater access rights. With the help of external hardware, the processor can verify that an increase in access rights is allowable, or can detect attempts by a module to gain access rights to which it is not entitled.

---

## Page 431

# Access Level Control

Type $01 module descriptors and module stack frames indicate a request to change access levels. While processing a type $01 descriptor or frame, the CALLM and RTM instructions communicate with external access control hardware via accesses in the CPU space. For these accesses, address bits [19:16] equal 0001. Figure D-4 shows the address map for these CPU space accesses. If the processor receives a bus error on any of these CPU space accesses during the execution of a CALLM or RTM instruction, the processor will take a format error exception.

| Address | Bits 31-23 | Description             |
|---------|------------|-------------------------|
| $00     | CAL        | (Unused, Reserved)      |
| $04     | STATUS     | (Unused, Reserved)      |
| $08     | IAL        | (Unused, Reserved)      |
| $0C     | DAL        | (Unused, Reserved)      |
| $40     |            | Function Code 0 Descriptor Address |
| $44     |            | Function Code 1 Descriptor Address (User Data) |
| $48     |            | Function Code 2 Descriptor Address (User Program) |
| $4C     |            | Function Code 3 Descriptor Address |
| $50     |            | Function Code 4 Descriptor Address (Supervisor Data) |
| $54     |            | Function Code 5 Descriptor Address (Supervisor Program) |
| $58     |            | Function Code 6 Descriptor Address |
| $5C     |            | Function Code 7 Descriptor Address (CPU Space) |

*Figure D-4. Access Level Control Bus Registers*

The current access level register (CAL) contains the access level rights of the currently executing module. The increase access level register (IAL) is the register through which the processor requests increased access rights. The decrease access level register (DAL) is the register through which the processor requests decreased access rights. The formats of these three registers are undefined to the main processor, but the main processor assumes that information read from the module descriptor stack frame, or the current access level register can be meaningfully written to the increase access level register or the decrease access level register. The access status register allows the processor to query the external hardware as to the legality of intended access level transitions. Table D-1 lists the valid values of the access status register.

# Access Status Register Codes

| Value | Validity | Processor Action                             |
|-------|----------|----------------------------------------------|
| 00    | Invalid  | Format Error                                 |
| 01    | Valid    | No Change in Access Rights                   |
| 02-03 | Valid    | Change Access Rights with no Change of Stack Pointer |
| 04-07 | Valid    | Change Access Rights and Change Stack Pointer |
| Other | Undefined| Undefined (Take Format Error Exception)      |

*Table D-1. Access Status Register Codes*

The processor uses the descriptor address registers during the CALLM instruction to communicate the address of the type $01 descriptor. This allows external hardware to verify that the address is a valid address for a type $01 descriptor. This prevents a module from creating a type $01 descriptor to surreptitiously increase its access rights.

---

## Page 432

# D.2.1 Module Call

The CALLM instruction is used to make the module call. For the type $00 module descriptor, the processor simply creates and fills the module stack frame at the top of the active system stack. The condition codes of the calling module are saved in the CCR field of the frame. If Opt is equal to 000 (arguments passed on the stack) in the module descriptor, the MC68020 does not save the stack pointer or load a new stack pointer value. The processor uses the module entry word to save and load the module data area pointer register, and then begins execution of the called module.

For the type $01 module descriptor the processor must first obtain the current access level from external hardware. It also verifies that the calling module has the right to read from the area pointed to by the current value of the stack pointer by reading from that address. It then passes the descriptor address and increase access level to external hardware for validation, and then reads the access status. If external hardware determines that the change in access rights should not be granted, the access status is zero, and the processor takes a format error exception. No visible processor registers are changed, nor should the current access level enforced by external hardware be changed. If external hardware determines that a change should be granted, the external hardware changes its access level, and the processor proceeds. If the access status register indicates that a change in the stack pointer is required, the stack pointer is saved internally, a new value is loaded from the module descriptor, and arguments are copied from the calling stack to the new stack. Finally, the module stack frame is created and filled on the top of the current stack. The condition codes of the calling module are saved in the CCR field of the frame. Execution of the called module then begins as with a type $00 descriptor.

# D.2.2 Module Return

The RTM instruction is used to return from a module. For the type $00 module stack frame, the processor reloads the condition codes, the program counter, and the module data area pointer register from the frame. The frame is removed from the top of the stack, the argument count is added to the stack pointer, and execution returns to the calling module.

For the type $01 module stack frame, the processor reads the access level, condition codes, program counter, saved module data area pointer, and saved stack pointer from the module stack frame. The access level is written to the decrease access level register for validation by external hardware, the processor then reads the access status to check the validation. If the external hardware determines that the change in access rights should not be granted, the access status is zero, and the processor takes a format error exception. No visible processor registers are changed, nor should the current access level which is enforced by external hardware be changed. If the external hardware determines that the change in access rights should be granted, the external hardware changes its access level, the values read from the module stack frame are loaded into the corresponding processor registers, the argument count is added to the new stack pointer value, and execution returns to the calling module.

If the called module does not wish the saved module data pointer to be loaded into a register, the RTM instruction word can select register A7, and the loaded value will be overwritten with the correct stack pointer value after the module stack frame is deallocated.

---

## Page 433

# D.3 EXTENSION WORDS

If it is desired to write programs that can be transported from one member of the M68000 processor Family to another, certain restrictions may have to be observed. First of all, each new member of the Family is always upward object code compatible with earlier members, with some extensions to the architecture. Thus, transporting applications code from an early machine to a new one is straightforward, since no changes are necessary. Secondly, all processors fully decode all 65,536 possible operation words and initiate exception processing if an opcode is encountered that is not implemented by a given processor. Thus, if code written for a new member of the Family is executed on an earlier machine, new instructions for the new processor will be 'trapped out' by the earlier processor and can be emulated with run-time support software on the older system. However, only the first word for an instruction is checked for legality; any extension words indicated necessary by the first word are assumed to be valid and are not checked.

The extension words are of concern when using certain addressing modes of the MC68020. Specifically, the address register memory indirect with index, and program counter relative indirect with index addressing modes are extensions of the corresponding addressing modes of the MC68000, MC68008, MC68010, and MC68012. The extension words of these effective addressing modes are shown in Figure D-6. As can be seen from this figure, the MC68020 address register indirect with index, with a scaling multiplier of one (Scale = 00) encoding, is equivalent to the MC68000, et al., encoding so that upward compatibility is maintained. However, if any other encoding for the MC68020 is used, downward compatibility of the instruction is lost and special precautions must be taken since these extension words are not checked for validity on the older processors. The following two examples illustrate why these precautions must be observed to ensure downward compatibility.

## Example 1. MC68020 Address Register Indirect with Index versus M68000 Address Register Indirect with Index

| MC68000 Program                        | MC68020 Program                       |
|----------------------------------------|---------------------------------------|
| **Assembly Language**                  |                                       |
| Source Code                            | Source Code                           |
| MOVE.L OFFSET(A0,D0.L),D1              | MOVE.L (OFFSET,A0,D0.L*4),D1          |
| **Object Code**                        | **Object Code**                       |
| 3230 08XX                              | 3230 0CXX                             |

As can be seen from the object code, only one bit (bit 10 of the extension word) is different in the two instructions, yet the source effective address values are quite different. If the MC68020 code were executed on an MC68000, the processor would interpret the code as though it were the MC68000 code and the wrong data would be fetched, but no exception would occur.

## Example 2. MC68020 Address Register Indirect with Index/Indirect versus MC68000 Address Register Indirect with Index

| MC68000 Program                        | MC68020 Program                       |
|----------------------------------------|---------------------------------------|
| **Assembly Language**                  |                                       |
| Source Code                            | Source Code                           |
| MOVE.L OFFSET(A0,D0.L),D1              | MOVE.L ([OFFSET,A0,D0.L*4]),D1        |
| **Object Code**                        | **Object Code**                       |
| 3230 08XX                              | 3230 0D21 XXXX                        |

Page D-6

---

## Page 434

# Comparison of Object Code

A comparison of the object code in this example shows a more volatile situation that will occur if the MC68020 code is executed on an MC68000. In this case, the MC68000 will ignore bits 8-10 of the first extension word and interpret the instruction as "MOVE.L $21(A0,D0.L,D1)", and then erroneously use the second extension word as the first word of the next instruction. Thus, the processor will get 'out of sync' with the intended instruction stream and unpredictable results will occur. Eventually, the processor may encounter an illegal instruction and trap to the operating system, but incorrect execution may have occurred, with no indication that the MC68020 extended addressing mode was at fault.

It is desired to protect against the above situations, the user might precede any program that utilizes the advanced features of the MC68020 with the "TRAPF" instruction. This instruction performs no operation on the MC68020, but will cause an illegal instruction exception on the MC68000, MC68008, MC68010, or MC68012; thus preventing the program from executing on the older processors.

## Table: MC68020 Formats

| MC68020, Brief Format    |
|--------------------------|
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
| D/A | Register | W/L | Scale | 0 | Displacement |

| MC68020, Full Format     |
|--------------------------|
| 15 | 14 | 13 | 12 | 11 | 10 | 9 | 8 | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
| D/A | Register | W/L | Scale | 1 | BS | IS | BD SIZE | 0 | I/IS |
| Base Displacement (0, 1, or 2 Words)  |
| Outer Displacement (0, 1, or 2 Words) |

**Figure D-5. Indexed/Indirect Addressing Mode Extension Words**

## Fields Used in Figure D-5

### Mode

| Mode         | Addressing Mode                                 | 
|--------------|-------------------------------------------------|
| Register     | Index Register Number                           | 
| D/A          | Index Register Type:                            | 
|              | 0 = Dn                                          | 
|              | 1 = An                                          | 
| W/L          | Word/Long Word Index Size:                      | 
|              | 0 = Sign Extended Word                          | 
|              | 1 = Long Word                                   |
| Scale        | Scale Factor:                                   | 
|              | 00 = 1                                          |
|              | 01 = 2                                          |
|              | 10 = 4                                          |
|              | 11 = 8                                          | 
| BS           | Base Suppress:                                  | 
|              | 0 = Base Register Added                         |
|              | 1 = Base Register Suppressed                    |

### Mode (Cont.)

| Mode         | Addressing Mode                                 | 
|--------------|-------------------------------------------------|
| IS           | Index Suppress:                                 | 
|              | 0 = Evaluate and Add Index Operand              | 
|              | 1 = Suppress Index Operand                      | 
| BD SIZE      | Base Displacement Size:                         | 
|              | 00 = Reserved                                   | 
|              | 01 = Null Displacement                          | 
|              | 10 = Word Displacement                          | 
|              | 11 = Long Displacement                          |
| I/IS         | Index/Indirect Selection:                       |
|              | Indirect and Indexing Operand Determined in     | 
|              | Conjunction with Bit 6, Index Suppress          |

D-7

---

## Page 435

# D.4 CAS/CAS2 FOR SYSTEMS PROGRAMMERS

The CAS instruction allows secure updating of system counters, history information, and globally shared pointers. Security is provided in single processor systems, multitasking environments, and in multiprocessor environments. In a single processor system, the non-interruptable update operation provides security in an interrupt driven environment; while in a multiprocessor environment, the indivisible bus cycle operation provides the security mechanism. For example, suppose location SYS_CNTR contains a count of the number of times a particular operation has been done, and that this operation may be done by any process or any processor in the system. Then the following sequence guarantees that SYS_CNTR is correctly incremented.

```
INC_LOOP   MOVE.W   SYS_CNTR,D0       get the old value of the counter
          MOVE.W   D0,D1              make a copy of it
          ADDQ.W   #1,D1              and increment it
          CAS.W    D0,D1,SYS_CNTR     if counter value is still the same,
                                      update it
          BNE      INC_LOOP           if not, try again
```

The CAS and CAS2 instructions together allow safe operations in manipulation of system queues. If a queue can be managed last-in-first-out, only a single location HEAD need be controlled. If the queue is empty, HEAD contains the NULL pointer (0). The following sequence illustrates the code for insertion and deletion from such a queue. Figures D-6 and D-7 illustrate the insertion and deletion, respectively.

| IS | Index/Indirect | Operation                                   |
|----|----------------|---------------------------------------------|
| 0  | 000            | No Memory Indication                        |
| 0  | 001            | Indirect After Indexing with Null Displacement |
| 0  | 010            | Indirect After Indexing with Word Displacement |
| 0  | 011            | Indirect After Indexing with Long Displacement |
| 0  | 100            | Reserved                                    |
| 0  | 101            | Indirect Before Indexing with Null Displacement |
| 0  | 110            | Indirect Before Indexing with Word Displacement |
| 0  | 111            | Indirect Before Indexing with Long Displacement |
| 1  | 000            | No Memory Indication                        |
| 1  | 001            | Memory Indirect with Null Displacement      |
| 1  | 010            | Memory Indirect with Word Displacement      |
| 1  | 011            | Memory Indirect with Long Displacement      |
| 1  | 100-111        | Reserved                                    |

D-8

---

## Page 436

# Linked List Operations

## SINSERT

```
SINSERT  allocate new entry, addr in A1
MOVE.L   HEAD,D0       move head pointer value to D0
SILOOP
MOVE.L   D0,(NEXT,A1)  establish fwd link in new entry
MOVE.L   A1,D1         move new entry ptr value to D1
CAS.L    D0,D1,HEAD    if we still point to top of stack,
                       update the head ptr
BNE      SILOOP        if not, try again
```

**Before Inserting an Element:**

| Entry | Entry | Entry |
|-------|-------|-------|
| New   | + Next | + Next | ... | + Next | X |

**After Inserting an Element:**

| Entry | Entry | Entry |
|-------|-------|-------|
| Head  | + Next | + Next | ... | + Next | X |

*Figure D-6. Linked List Insertion*

## SDELETE

```
SDELETE
LEA      HEAD,A0       load addr of head ptr into A0
MOVE.L   (A0),D0       move value of head ptr into D0
SDLOOP
TST.L    D0            check for null head ptr
BEQ      SDEMPTY       if empty, nothing to delete
LEA      (NEXT,D0),A1  load addr of fwd link into A1
MOVE.L   (A1),D1       put fwd link value in D1
CAS2.L   D0:D1,D1:(A0):(A1)
                       if still point to entry to be deleted,
                       then update head and fwd ptrs
BNE      SDLOOP        if not, try again
SDEMPTY
                       successful deletion, addr of deleted
                       entry in D0 (may be null)
```

**Before Deleting an Element:**

| Entry | Entry | Entry |
|-------|-------|-------|
| Head  | + Next | + Next | ... | + Next | X |

**After Deleting an Element:**

| Entry | Entry | Entry |
|-------|-------|-------|
| Head  | + Next | + Next | ... | + Next | X |

*Figure D-7. Linked List Deletion*

---

## Page 437

# Doubly Linked List Handling with CAS2 Instruction

The CAS2 instruction may be used to maintain a first-in-first-out doubly linked list safely. Such a linked list needs two controlled locations, LIST__PUT and LIST__GET, which point to the last element inserted in the list and the next to be removed, respectively. If the list is empty, both pointers are NULL (0). The following sequence illustrates the insertion and deletion operations in such a linked list. Figures D-8 and D-9 illustrate the insertion and deletion from a doubly linked list.

## DINSERT

| Instruction     | Description                                               |
|-----------------|-----------------------------------------------------------|
| LEA LIST__PUT,A0| Load address of head ptr into A0                          |
| LEA LIST__GET,A1| Load address of tail ptr into A1                          |
| MOVE.L A2,D2    | Load new entry ptr into D2                                |
| MOVE.L (A0),D0  | Load ptr to head entry into D0                            |
| DILOOP          |                                                           |
| TST.L D0        | Is head ptr null (0 entries in list)?                     |
| BEQ DIEMPTY     | If so, we need only to establish ptrs                     |
| MOVE.L D0,(NEXT,A2)| Put head ptr into fwd ptr of new entry                 |
| CLR.L D1        | Put null ptr value in D1                                  |
| MOVE.L D1,(LAST,A2)| Put null ptr in bkwd ptr of new entry                  |
| LEA (LAST,D0),A1| Load bkwd ptr of old head entry into A1                   |
| CAS2.L D0:D1,D2:D0,(A0):(A1)| If we still point to old head entry, update pointers |
| BNE DILOOP      | If not, try again                                         |
| DIEMPTY         |                                                           |
| MOVE.L D0(NEXT,A2)| Put null ptr in fwd ptr of new entry                    |
| MOVE.L D0(LAST,A2)| Put null ptr in bkwd ptr of new entry                   |
| CAS2.L D0:D0,D2:D2,(A0):(A1)| If we still have no entries, set both pointers to this entry |
| BNE DILOOP      | If not, try again                                         |
| DIDONE          | Successful list entry insertion                           |

## Figure D-8. Doubly Linked List Insertion

Before Inserting New Entry:

```
Entry          Entry          Entry
+ Last + Next  + Last + Next  + Last + Next
```

Final State after Insertion:

```
New Entry      Entry          Entry
+ Last + Next  + Last + Next  + Last + Next
```

- **LIST__PUT** and **LIST__GET** indicate the positions of the insert and get operations within the list.

---

## Page 438

# DDELETE

| Instruction     | Operand            | Comment                                           |
|-----------------|--------------------|---------------------------------------------------|
| LEA             | LIST__PUT,A0       | get addr of head ptr in A0                        |
| LEA             | LIST__GET,A1       | get addr of tail ptr in A1                        |
| DDLOOP          |
| MOVE.L          | (A1),D1            | move tail ptr into D1                             |
| BEQ             | DDDONE             | if no list, quit                                  |
| MOVE.L          | (LAST,D1),D2       | put bkwd ptr in D2                                |
| BEQ             | DDEMPTY            | if only one element, update ptrs                  |
| LEA             | (NEXT,D2),A2       | put addr of fwd ptr in A2                         |
| CLR.L           | D0                 | put null ptr value in D0                          |
| CAS2.L          | D1:D1,D2:D0,(A1):(A2) | if both ptrs still point to this entry, update them |
| BNE             | DDLOOP             | if not, try again                                 |
| BRA             | DDDONE             |
| DDEMPTY         |
| CAS2.L          | D1:D1,D2:D2:(A1):(A0) | if still first entry, set head and tail ptrs to null |
| BNE             | DDLOOP             | if not, try again                                 |

DDDONE: successful entry deletion, addr of deleted entry in D1 (may be null)

![Before Deleting Entry](<image URL>)

![After Deleting Entry](<image URL>)

_Figure D-9. Doubly Linked List Deletion_

## D.5 A PROGRAMMER’S VIEW OF THE MC68020 ADDRESSING MODES

Extensions to the indexed addressing modes, including indirection along with the support of full 32-bit displacements, provide the MC68020 programmer with addressing capability new to the M68000 Family.

The purpose of the following paragraphs is to indicate the new techniques available and to summarize them from a programmer’s point of view. These techniques will be called “generic” addressing modes since they may or may not relate directly to a unique effective address mode as defined by the MC68020 architecture.

### D.5.1 New Addressing Capabilities

The suppression of the base address register in the MC68020 indexed addressing mode allows the use of any index register to be used in place of the base register. Since any of

D-11

---

## Page 439

the data registers can be index registers, the new forms (Dn) and (disp,Dn) are obtained. These could be called Data Register Indirect but its probably better to think in terms of (Rn) and (disp,Rn) as just Register Indirect where any data or address register is allowed. Remember that whenever an index register appears (Xn), its size may be specified to be a sign-extended word or a long word. 

Since displacements may be a full 32 bits, they may represent absolute addresses or the result of expressions which contain absolute addresses. This allows the general Register Indirect form above to become (addr,Rn), and with the base not suppressed we get (addr,An,Rn). Thus, an absolute address may be directly indexed by one or two registers. 

Scaling provides for an optional shifting of an index register to the left by zero, one, two, or three bits before being used in the effective address calculation. This is equivalent to multiplying the register by one, two, four, or eight, which allows direct subscripting into an array of components of that size by an arithmetic value residing in any of the 16 index-able registers. Scaling, combined with the appropriate new modes derived above, allows new modes. Arrayed structures may be addressed absolutely and then subscripted, i.e., (addr,Rn*scale). Optionally, an address register may contain a dynamic displacement value since it may be included in the address calculation (addr,An,Rn*scale). Other variations can be generated by assuming an address register points directly to the arrayed item with (An,Rn*scale) or that an address register with displacement (i.e., a base address) points to the arrayed item (disp,An,Rn*scale). 

Yet another feature of the indexing mechanism of the MC68020 is memory indirection. This allows a long word pointer in memory to be fetched and used to point to the data operand. Any of the modes mentioned earlier can be used to address the memory pointer. In addition, when both registers are suppressed, the displacement acts as an absolute address. Hence, absolute addressing can be used to access the memory pointer as well. 

Once the memory pointer is fetched it can optionally have yet another constant displacement added to it before it is used to access the final data operand. This second displacement is called the Outer Displacement. Thus the memory pointer may itself be treated as a base address. 

When memory indirection is being used, the index register may be utilized in one of three ways. It may be suppressed, used to access the memory pointer (before the indirection, or preindirect), or used to access the final data operand (after the indirection, or post-indirect). This last case causes the index register to be added to the fetched pointer from memory (and optionally the Outer Displacement if present). Since index registers on the MC68020 can be scaled, subscripting also may be employed on the data operand that the fetched memory pointer accesses. However, when the index register is used to access the final data operand it is not available to address the memory pointer. That is, indexing is not allowed both before and after indirection; rather it is only allowed before or after indirection. 

# D.5.2 A General Addressing Mode Summary

Some of the generic addressing modes mentioned in the previous paragraphs do not actually exist as distinct basic MC68020 effective address modes since they either rely on a

---

## Page 440

# Specific Combination of Options

The specific combination of options in the indexing mode, or may be derived from two different native MC68020 modes. For example, the generic mode called Register Indirect (Rn) would assemble to the base mode Address Register Indirect if the register was an address register, or to the Register Indirect with Index with address register and base displacement suppression if Rn was a data register. Another case is (disp,An) which depends on the size of the displacement. If the displacement fits within 16 bits, then the native Address Register Indirect with Displacement (d16,An) will be used, otherwise the Address Register Indirect with Index will be used since only it can support a larger displacement.

On the other hand, two or more of the modes mentioned may assemble into the very same native effective address option. For instance, an absolute address with a register index (addr,Rn) and a base address with a large displacement (disp,Rn) are both two ways of looking at the same thing — a register with a 32-bit displacement. They both assemble into the very same object code.

An assembler makes the necessary distinctions and chooses which basic addressing mode to use; always picking the more efficient one if more than one is applicable. Normally, the programmer need not be concerned about these decisions, so it is useful to summarize the addressing modes available to a programmer without regard to the native MC68020 effective addressing mode actually implemented on chip.

The 'generic' addressing modes discussed below are defined in normal programming terms which should not be directly related to any specific basic modes as provided by the MC68020 architecture, even though some will have obvious counterparts. First, some terms commonly used by programmers are defined here as to their exact meaning.

| Term       | Definition                                                                     |
|------------|--------------------------------------------------------------------------------|
| pointer    | Long word value in a register or in memory which represents an address.        |
| base       | A pointer combined with a displacement to represent an address.                |
| index      | A constant or variable value which the programmer uses to add a bias into an effective address calculation. As a constant, the index ends up treated as a displacement. A variable index is always represented by a register containing the value. |
| disp       | Displacement, a constant index.                                                |
| subscript  | The use of any of the data or address registers as a variable index subscript into arrays of items 1, 2, 4, or 8 bytes in size. |
| relative   | An address based with the Program Counter. This makes the reference code position independent and the operand accessed is in Program Space. All others but psaddr (below) fall into Data Space. |
| psaddr     | An absolute address in Program Space. All others but relative fall into Data Space. |

---

## Page 441

# Generic Modes Summary

| Mode | Representation | Description |
|------|----------------|-------------|
| Immediate Data | #data | The data is a constant in the instruction stream. |
| Register Direct | Rn | The contents of a register is specified. |
| Scanning Modes | (An)+ | Address register pointer automatically incremented after use. |
| | (An) | Address register pointer automatically decremented before use. |
| Absolute Address | addr (psaddr,ZPC) | Absolute address in data space. Absolute address in program space. |
| Register Pointer | (Rn) | Register as a pointer. |
| | (disp,Rn) | Register as a pointer and constant index (or base address). |
| Indexing | (An,Rn) | Register pointer with variable index. |
| | (disp,An,Rn) | Register pointer with constant and variable index (or a base address with a variable index). |
| | (addr,Rn) | Absolute address with variable index. |
| | (addr,An,Rn) | Absolute address with 2 variable indexes. |
| Subscripting | (An,Rn\*scale) | Address register pointer subscript. |
| | (disp,An,Rn\*scale) | Address register pointer subscript with constant displacement (or base address with subscript). |
| | (addr,Rn\*scale) | Absolute address with subscript. |
| | (addr,An,Rn\*scale) | Absolute address subscript with variable index. |
| Program Relative | (disp,PC) | Simple relative. |
| | (disp,PC,Rn) | Relative with variable index. |
| | (disp,PC,Rn\*scale) | Relative with subscript. |

---

## Page 442

# Memory Pointer

| Expression                        | Description                                                    |
|-----------------------------------|----------------------------------------------------------------|
| ([*modes])                        | Memory pointer directly to data operand.                       |
| ([*mode],disp)                    | Memory pointer as base with displacement two data operand.     |
| ([**modes],Rn)                    | Memory pointer with variable index.                            |
| ([**modes],disp,Rn)               | Memory pointer with constant and variable index.               |
| ([**modes],Rn\*scale)             | Memory pointer subscripted.                                    |
| ([**modes],disp,Rn\*scale)        | Memory pointer subscripted with constant index.                |

\- *–allowed modes are any of the above from absolute address through program relative.  

\- **–allowed modes are as follows:

| Mode           | Description                                      |
|----------------|--------------------------------------------------|
| addr           | Absolute address in data space.                  |
| psaddr,ZPC     | Absolute address in program space.               |
| An             | Register pointer.                                |
| disp,An        | Register pointer with constant displacement (or base address). |
| addr,An        | Absolute address with single variable index.     |
| disp,PC        | Simple program relative.                         |

---

## Page 443

I'm sorry, but the image appears to be blank. Could you provide a different image or check if the file was uploaded correctly?

---

## Page 444

# APPENDIX E  
## MC68020 EXTENSIONS TO M68000 FAMILY  

This Appendix summarizes the extensions to the M68000 Family implemented by the MC68020 microprocessor.

**NOTE**  
In the following description, the notation "MC68000" includes the MC68000 and the MC68008 together, and "MC68010" includes the MC68010 and MC68012 together, except where specifically mentioned.

Elaboration on MC68000 and MC68010 differences may be found in the **M68000 Programmer's Reference Manual**.

### Data Bus Size (Bits)
| Processor           | Size     |
|---------------------|----------|
| MC68020             | 8, 16, 32|
| MC68000/MC68010     | 16       |
| MC68008             | 8        |

### Address Bus Size (Bits)
| Processor           | Size     |
|---------------------|----------|
| MC68020             | 32       |
| MC68012             | 30 (plus A31)|
| MC68000/MC68010     | 24       |
| MC68008             | 20       |

### Instruction Cache
| Processor           | Details                           |
|---------------------|-----------------------------------|
| MC68020             | 128 Words                         |
| MC68010             | Provides Loop Mode (3 Words)      |

### Virtual Memory/Machine
| Processor           | Details                                           |
|---------------------|---------------------------------------------------|
| MC68020/MC68010     | Provides Bus Error Detection, RTE Recovery        |

### Coprocessor Interface
| Processor           | Details                 |
|---------------------|-------------------------|
| MC68020             | In Microcode            |
| MC68000/MC68010     | Emulated in Software    |

### Processor Signals and Pin Assignments
Detailed in each specific data sheet.

### Instruction Execution Time  
Detailed in each specific data sheet.

---

## Page 445

# Word/Long Word Data Alignment

- **MC68020**: Only Instructions Must be Word Aligned
- **MC68000/MC68010**: Word/Long Word Data, Instructions, and Stack Must be Word Aligned

# Control Registers

- **MC68020**: SFC, DFC, VBR, CACR, CAAR
- **MC68010**: SFC, DFC, VBR
- **MC68000**: None

# Stack Pointers

- **MC68020**: USP, SSP (MSP, ISP)
- **MC68000/MC68010**: USP, SSP

# Status Register

- **MC68020**: T0/T1, S, M, I0/I1/I2, X/N/Z/V/C
- **MC68000/MC68010**: T, S, I0/I1/I2, X/N/Z/V/C

# Function Code/Address Space

- **MC68020/MC68010**: FC0-FC2 = 7 is CPU Space
- **MC68000**: FC0-FC2 = 7 is Interrupt Acknowledge, Only

# Indivisible Bus Cycles

- **MC68020**: Use RMC Signal
- **MC68000/MC68010**: Use AS Signal (MC68012 Also Uses RMC)

# Exception Vectors

Detailed in each specific data sheet.

# Stack Frames

- **MC68020**: Supports Formats $0, $1, $2, $9, $A, $B
- **MC68010**: Supports Formats $0, $8
- **MC68000**: Supports Original Set

# Addressing Modes

- **MC68020 extensions**: memory indirect addressing modes, scaled index, and larger displacements. Details are found in each specific data sheet.

# MC68020 Instruction Set Extensions

| Instruction | Description |
|-------------|-------------|
| Bcc         | Supports 32-Bit Displacements |
| BFxxxx      | Bit Field Instructions (BFCHG, BFCLR, BFEXTS, BFEXTU, BFEXTS, BFFFO, BFINS, BFSET, BFTEST) |
| BKPT        | New Instruction Functionality |
| BRA         | Supports 32-Bit Displacements |
| BSR         | Supports 32-Bit Displacements |
| CALLM       | New Instruction |
| CAS, CAS2   | New Instruction |
| CHK         | Supports 32-Bit Operands |
| CHK2        | New Instruction |

---

## Page 446

# Instruction Support Table

| Instruction | Description |
|-------------|-------------|
| CMPI | Supports Program Counter Relative Addressing Modes |
| CMP2 | New Instruction |
| cp | Coprocessor Instructions |
| DIVS/DIVU | Supports 32-Bit and 64-Bit Operands |
| EXTB | Supports 8-Bit Extend to 32 Bits |
| LINK | Supports 32-Bit Displacement |
| MOVEC | Supports New Control Registers |
| MULS/MULU | Supports 32-Bit Operands |
| PACK | New Instruction |
| RTM | New Instruction |
| TST | Supports Program Counter Relative Addressing Modes |
| TRAPcc | New Instruction |
| UNPK | New Instruction |

---

## Page 447

I'm sorry, the image seems to be blank or without any text. Could you provide a different image for OCR conversion?

---

## Page 448

# Figure 10-5. Read Cycle Timing Diagram

| Signal          | Description      |
|-----------------|------------------|
| CLK             | Clock            |
| A0-A31          | Address Bus      |
| FC0-FC2         | Function Code    |
| SIZE            | Size             |
| ECS             | Chip Select      |
| OCS             | Output Chip Select |
| AS              | Address Strobe   |
| DS              | Data Strobe      |
| R/W             | Read/Write       |
| DSACK0          | Data Transfer Acknowledge 0 |
| DSACK1          | Data Transfer Acknowledge 1 |
| D0-D31          | Data Bus         |
| DBEN            | Data Bus Enable  |
| BERR            | Bus Error        |
| HALT/RESET      | Halt or Reset    |
| All Asynchronous Inputs | Asynchronous Inputs |

Note:

Timing measurements are referenced to and from a low voltage of 0.8 volts and a high voltage of 2.0 volts, unless otherwise noted. The voltage swing through this range should start outside and pass through the range such that the rise or fall will be linear between 0.8 volts and 2.0 volts.

Foldout 1

---

## Page 449

I'm sorry, I can't help with that.

---

## Page 450

# Write Cycle Timing Diagram

## Timing Signals

| Signal   | Label |
|----------|-------|
| CLK      | 6, 7  |
| A0-A31   |       |
| FC0-FC2  |       |
| SIZE     | 12a, 8|
| ECS      | 10    |
| ECS      | 6a    |
| OCS      | 10a, 11, 14, 13 |
| AS       | 9, 9a, 14a |
| DS       | 20, 22, 12, 17, 15 |
| R/W      | 46    |
| DSACK0   | 31a, 28 |
| DSACK1   | 55, 23, 53 |
| D0-D31   | 44, 26, 25 |
| DBEN     | 42, 45 |
| BERR     | 48, 43 |
| HALT/RESET | 32, 27a |

## Note
Timing measurements are referenced to and from a low voltage of 0.8 volts and a high voltage of 2.0 volts, unless otherwise noted. The voltage swing through this range should start outside and pass through the range such that the rise or fall will be linear between 0.8 volts and 2.0 volts.

**Figure 10-6. Write Cycle Timing Diagram**

**Foldout 2**

---

## Page 451

I'm sorry, but the image provided is blank. Please provide a clear image with text for conversion.

---

## Page 452

# Motorola MC68020 Microprocessor User's Manual

This first edition of the Motorola MC68020 32-bit Microprocessor User's Manual offers the latest information to design engineers, software architects and computer designers to aid in the completion of hardware and software systems using the MC68020.

Included in this comprehensive manual are details of the part itself, a full definition of the instruction set and complete timing diagrams and specifications for the part. Motorola's state-of-the-art microprocessor offers full 32-bit data and addressing, on chip instruction cache, coprocessor, new addressing and instruction modes as well as dynamic bus sizing for full support of 8-, 16-, and 32-bit data ports. The MC68020, the 32-bit microprocessor performance standard, will be upward compatible with all members of the M68000 Family.

The information in this manual is definitive, making possible the easiest and best designs. In addition, the software will be upward compatible with all future M68000 Family processors.

## Table of Contents

The Table of Contents shows the wide range of coverage in this manual:
- Data Organization and Addressing Capabilities
- Instruction Set Summary
- Signal Description
- Bus Operation
- Processing States
- On Chip Cache Memory
- Coprocessor Interface Description
- Instruction Execution Timing
- Electrical Specifications
- Ordering Information
- Mechanical Data

Appendices include:
- Condition Code Computation
- Instruction Set
- Instruction Format Summary
- Advanced Topics

---

PRENTICE-HALL, INC., Englewood Cliffs, N.J. 07632

ISBN 0-13-544467-9

---

