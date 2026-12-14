# Modular Server Rack — Feature Roadmap & Ideas

> **Note:** This is a living collection of planned features and endgame ideas for **Modular Server Rack**. Items are listed without version numbers or timelines — order, scope, and balance may evolve based on development and community feedback.

---

## 1. Live Telemetry & Detachable Graph Windows

Pop-out monitoring windows inside the Datacenter Console with real-time charts so operators can watch their infrastructure breathe at a glance:

- **Power & Thermal Graphs:** Live kW draw, peak demand, room temperature, and worst-rack chassis temperature over time.
- **Cluster & Resource Utilization:** Live CPU MHz/overcommit load, ECC RAM allocation, GPU/VRAM utilization, and SAN I/O throughput.
- **Network & Economy:** WAN/LAN transfer speeds, active SLA `Cr/hr` revenue, and future AI training loss / inference demand curves.
- **Multi-Window Workflow:** Pop out one or more focused graph windows alongside the main Console without blocking workflow.

---

## 2. Physical Comms Dish & Antenna Uplink

Ground off-world WAN connectivity in physical Stationeers engineering instead of passive rack modules alone:

- **Dish / Antenna Integration:** Connect WAN Uplink Modules to physical Satellite Dishes or a dedicated Comms Antenna connector on the same Data Cable network to unlock or scale external bandwidth.
- **Environmental Engineering:** Encourage rooftop antenna arrays, dish redundancy, and weather/signal considerations, with clean configuration options so existing bases remain playable.

---

## 3. Hardware Failure, Maintenance & High-Availability Failover

Bring real enterprise reliability engineering — and a deeper reason to keep spare hardware, status LEDs, the Laptop, and the Assembly Workbench busy:

- **Stress-Driven Component Wear & Failure:** Running hot, pushing sustained heavy loads, thin-air cooling stress, or power disturbances gradually wear CPUs, RAM, GPUs, SSDs, and power stages. Failed parts trigger red status LEDs and Locate beacons so you can walk the aisle, diagnose the faulty module with your Laptop, and swap it out (front hot-swap for SSDs/network modules, Workbench swap for internal Compute parts).
- **Backup Infrastructure & Snapshots:** Automated SAN dataset snapshots to a designated Backup Storage Group so a storage outage doesn't force a full WAN re-download.
- **Active-Passive / HA Failover Groups:** Assign standby Failover clusters that automatically take over VMs when a primary rack loses power, overheats, or suffers a hardware failure — keeping strict SLAs intact.
- **Optional Difficulty Toggle:** Configurable in Mod Config so players who prefer chill building without wear can disable failures anytime.

---

## 4. Endgame: Dedicated AI Accelerator Cards & Self-Hosted Foundation Models

An ambitious post-Tier 4 endgame that transitions the player from renting racks to clients into operating their own off-world Frontier AI Lab & Cloud Platform:

- **Post-Tier 4 AI Accelerator Cards:** Specialized ultra-dense compute/HBM accelerator hardware beyond Tier 4 GPUs, pushing serious multi-rack power delivery and high-capacity Stationeers cooling loops.
- **Build & Train Your Own AI Models:** Design and launch massive multi-stage training runs on dedicated AI Accelerator clusters with large SAN checkpoint storage and live training/convergence telemetry.
- **Deploy the Full Production Stack:** Publishing a trained model requires orchestrating your own full service infrastructure:
  - **Web / API Servers** (CPU, WAN bandwidth, and Firewall security)
  - **Model & User Data Storage** (high-I/O All-Flash SAN)
  - **AI Accelerator Inference Clusters** (serving live requests and meeting peak user demand)
- **Living Demand & Model Generation Cycle:**
  - Newly published models attract surging off-world demand — meeting it with low latency and high uptime drives major revenue.
  - Over time, usage naturally declines as newer competing models emerge across the solar system.
  - Sustaining and growing your platform requires expanding power, cooling, storage, and AI Accelerator capacity to train and launch progressively larger, more demanding next-generation LLMs while keeping live services online.
