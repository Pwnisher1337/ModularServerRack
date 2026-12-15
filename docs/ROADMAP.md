# Modular Server Rack — Feature Roadmap & Ideas

> **Note:** This is a living collection of planned features and endgame ideas for **Modular Server Rack**. Items are listed without version numbers or timelines — order, scope, and balance may evolve based on development and community feedback.

---

## 1. Live Telemetry & Detachable Graph Windows *(In Progress)*

Pop-out monitoring windows inside the Datacenter Console with real-time charts so operators can watch their infrastructure breathe at a glance:

- [x] **Power & Thermal Graphs:** Live per-component kW draw and peak rack chassis temperature (with 60°C throttle threshold line) plotted inline on Overview and in the detachable Telemetry Monitor *(ambient room temperature curve planned)*.
- [x] **Resource Utilization Graphs:** Live multi-series CPU MHz %, live ECC RAM %, live GPU TFLOPS %, and live SAN usage % rolling plots *(per-cluster graphs and SAN I/O throughput curve planned)*.
- [ ] **Network & Economy Graphs:** WAN/LAN transfer speed plot, plotted SLA `Cr/hr` revenue chart *(live `Cr/hr` telemetry is sampled/badged; dedicated plot planned)*, and future AI training loss / inference demand curves.
- [x] **Multi-Window Workflow:** Detachable pop-out window architecture with a live resizable **Telemetry Monitor** alongside the main Console (stays open across tab switches and in Resume/Pinned mode), ready for additional focused graph windows.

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

An ambitious post-Tier 4 endgame that transitions the player from renting racks to clients into operating their own off-world Frontier AI Lab & Cloud Platform — giving every hardware class (WAN, LAN, SAN, CPU/RAM, and AI Accelerators) a vital late-game role:

- **Post-Tier 4 AI Accelerator Cards:** Specialized ultra-dense compute/HBM accelerator hardware beyond Tier 4 GPUs, pushing serious multi-rack power delivery and high-capacity Stationeers cooling loops.
- **Multi-Stage LLM Training Pipeline:**
  1. **Data Collection — Web Scrapers & Crawlers *(WAN + SAN + CPU)*:** Deploy scraper/crawler workers against off-world data sources (public colony nets, engineering blueprints, scientific archives, code repos). Fast feeds accumulate massive raw TB/PB datasets quickly with high noise; curated scientific/technical feeds download slower but yield higher knowledge density.
  2. **Data Curation, Sorting & Tokenization *(CPU + RAM + SAN I/O)*:** Spend compute clusters and fast SAN I/O running heavy deduplication, sorting, quality filtering, domain mixing, and tokenization passes — shrinking bloated raw scrapes into clean training shards and determining the dataset's quality ceiling.
  3. **Pre-Training Run *(AI Accelerators + LAN Fabric + Power/Cooling + SAN Checkpoints)*:** Select a model scale and curated dataset to launch an intense sustained training run. Multi-rack gradient sync stresses internal LAN Switch bandwidth, sustained near-100% power tests base power & cooling loops, periodic SAN checkpoints protect against thermal/hardware rollbacks, and live Training Loss graphs track convergence.
  4. **Post-Training — Fine-Tuning & RL Verification *(AI Accelerators + CPU Sandboxes)*:** Optional SFT and reinforcement/verification loops refine raw base weights into high-intelligence models (and mature published models can even help generate synthetic training data for future generations).
  5. **Evaluation & Publishing:** Benchmark finished models into a Model Card (intelligence, specialty strengths, cost-to-serve), name your release, and publish it to the solar system.
  6. **Hosting Your Trained LLMs *(Full-Stack Production Infrastructure)*:** Once published, you host your own LLMs directly on your datacenter — deploying and scaling the complete live stack needed to serve off-world users:
     - **Web / API Servers** *(CPU, RAM, WAN bandwidth, and Firewall security)*
     - **Model Weights & User Data Storage** *(high-I/O All-Flash SAN)*
     - **Compute & AI Accelerator Inference Clusters** *(serving live requests and meeting peak token demand)*
- **Living Demand & Next-Generation LLM Cycle:**
  - Newly hosted models attract surging off-world demand — meeting demand with low latency and high uptime drives major revenue, while throttling or outages cause user churn.
  - Over time, usage naturally declines as newer competing models raise the solar-system baseline — pushing you to keep your live hosted LLMs online while expanding power, cooling, scrapers, sorting clusters, and AI Accelerator farms to train and host progressively larger, more demanding next-generation LLMs.
