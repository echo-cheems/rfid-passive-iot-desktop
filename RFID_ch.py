# -*- coding: utf-8 -*-
import queue
import socket
import threading
import time
import tkinter as tk
from tkinter import ttk

import serial

# =========================
# Config
# =========================
GPS_SERIAL_PORT = "/dev/ttyUSB0"
GPS_BAUDRATE = 9600
RFID_SERVER_IP = "192.168.1.100"
RFID_SERVER_PORT = 8080

# =========================
# Global state
# =========================
connection_active = False
inventory_active = False

lat = ""
lon = ""


def open_gps_serial(port, baudrate):
    try:
        ser = serial.Serial(port, baudrate, timeout=0.5)
        if ser.is_open:
            print(f"GPS Serial Opened: {port} @ {baudrate}")
        return ser
    except Exception as exc:
        print(f"GPS Serial Open Failed: {exc}")
        return None


def convert_to_degrees(raw_value, direction):
    if not raw_value:
        return ""
    try:
        value = float(raw_value)
    except ValueError:
        return ""
    degrees = int(value / 100)
    minutes = value - (degrees * 100)
    decimal = degrees + (minutes / 60.0)
    if direction in ("S", "W"):
        decimal = -decimal
    return f"{decimal:.8f}"


def gps_loop(ser):
    global lat, lon
    while True:
        if ser and ser.in_waiting:
            try:
                line = ser.readline().decode("ascii", errors="ignore").strip()
            except Exception:
                line = ""
            if line.startswith("$GNGGA"):
                parts = line.split(",")
                if len(parts) > 5:
                    lat_val = convert_to_degrees(parts[2], parts[3])
                    lon_val = convert_to_degrees(parts[4], parts[5])
                    if lat_val:
                        lat = lat_val
                    if lon_val:
                        lon = lon_val
        time.sleep(0.05)


def send_request(request_command, server_ip, server_port):
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    try:
        s.settimeout(1.5)
        s.connect((server_ip, server_port))
        s.sendall(request_command)
        data = s.recv(1024)
        return data or None
    except Exception as exc:
        print(f"RFID request error: {exc}")
        return None
    finally:
        s.close()


def parse_rssi_and_epc(response_data):
    if not response_data or len(response_data) < 28:
        return None, None
    epc_code = response_data[14:26].hex().upper()
    rssi_hex = response_data[27:28].hex().upper()
    if not rssi_hex:
        return epc_code, None
    try:
        rssi_decimal = int(rssi_hex, 16)
    except ValueError:
        return epc_code, None
    rssi_value = -(256 - rssi_decimal)
    return epc_code, rssi_value


def send_data_loop(out_queue):
    global inventory_active, connection_active

    request_command_1 = b"\xff\x00\x0c\x09\x0d\x01\x0b\x00\x03\x01\x01\x01\x00\x00\x00\x64\xb2\x9e"
    request_command_2 = b"\xff\x00\x00\x0a\xcc\x96"
    request_command_3 = b"\x00\x00"

    while True:
        if connection_active and inventory_active:
            send_request(request_command_1, RFID_SERVER_IP, RFID_SERVER_PORT)
            response_2 = send_request(request_command_2, RFID_SERVER_IP, RFID_SERVER_PORT)
            if response_2:
                epc_code, rssi_value = parse_rssi_and_epc(response_2)
                if epc_code and rssi_value is not None:
                    out_queue.put(
                        {
                            "epc": epc_code,
                            "rssi": rssi_value,
                            "lat": lat or "N/A",
                            "lon": lon or "N/A",
                        }
                    )
            send_request(request_command_3, RFID_SERVER_IP, RFID_SERVER_PORT)
        time.sleep(0.5)


class RFIDApp:
    def __init__(self, root, out_queue):
        self.root = root
        self.out_queue = out_queue
        self.root.title("无源物联网标签检测系统")
        self.root.geometry("1100x680")
        self.root.minsize(980, 600)
        self.root.configure(bg="#f4f6fb")

        self.current_data = {"epc": "未开始盘存", "rssi": "未开始盘存", "lat": "N/A", "lon": "N/A"}
        self.epc_row_map = {}
        self.epc_count_map = {}
        self.row_counter = 0

        self._setup_styles()
        self._build_ui()
        self._set_status("当前状态：未连接", "#e74c3c")
        self._refresh_buttons()
        self._poll_queue()

    def _setup_styles(self):
        style = ttk.Style()
        try:
            style.theme_use("clam")
        except Exception:
            pass

        self.colors = {
            "primary": "#1d4ed8",
            "primary_dark": "#1e40af",
            "success": "#16a34a",
            "warning": "#f59e0b",
            "danger": "#dc2626",
            "text": "#0f172a",
            "muted": "#64748b",
            "card": "#ffffff",
            "border": "#e2e8f0",
            "bg": "#f4f6fb",
        }

        style.configure(
            "TLabel",
            background=self.colors["bg"],
            foreground=self.colors["text"],
            font=("Microsoft YaHei", 10),
        )
        style.configure(
            "Header.TLabel",
            background=self.colors["primary"],
            foreground="white",
            font=("Microsoft YaHei", 16, "bold"),
        )
        style.configure(
            "SubHeader.TLabel",
            background=self.colors["primary"],
            foreground="white",
            font=("Microsoft YaHei", 10),
        )
        style.configure(
            "Status.TLabel",
            background=self.colors["card"],
            foreground=self.colors["text"],
            font=("Microsoft YaHei", 11, "bold"),
            padding=8,
        )
        style.configure(
            "Card.TFrame",
            background=self.colors["card"],
            borderwidth=1,
            relief=tk.SOLID,
        )
        style.configure(
            "Primary.TButton",
            font=("Microsoft YaHei", 10, "bold"),
            foreground="white",
            background=self.colors["primary"],
            padding=(16, 8),
        )
        style.map(
            "Primary.TButton",
            background=[("active", self.colors["primary_dark"])],
            foreground=[("disabled", "#cbd5f5")],
        )
        style.configure(
            "Danger.TButton",
            font=("Microsoft YaHei", 10, "bold"),
            foreground="white",
            background=self.colors["danger"],
            padding=(16, 8),
        )
        style.map(
            "Danger.TButton",
            background=[("active", "#b91c1c")],
            foreground=[("disabled", "#fecaca")],
        )
        style.configure(
            "Table.Treeview",
            background="white",
            fieldbackground="white",
            foreground=self.colors["text"],
            rowheight=28,
            borderwidth=0,
        )
        style.configure(
            "Table.Treeview.Heading",
            font=("Microsoft YaHei", 10, "bold"),
            background="#eef2ff",
            foreground=self.colors["text"],
            relief=tk.FLAT,
        )
        style.map("Table.Treeview", background=[("selected", "#dbeafe")])

    def _build_ui(self):
        header = tk.Frame(self.root, bg=self.colors["primary"], height=80)
        header.pack(fill=tk.X)
        header.grid_columnconfigure(1, weight=1)
        tk.Label(
            header,
            text="无源物联网标签检测系统",
            bg=self.colors["primary"],
            fg="white",
            font=("Microsoft YaHei", 18, "bold"),
            padx=18,
            pady=12,
        ).grid(row=0, column=0, sticky="w")
        tk.Label(
            header,
            text="PIoT Control Panel",
            bg=self.colors["primary"],
            fg="white",
            font=("Microsoft YaHei", 10),
            padx=18,
        ).grid(row=1, column=0, sticky="w")

        content = tk.Frame(self.root, bg=self.colors["bg"])
        content.pack(fill=tk.BOTH, expand=True)

        dashboard = tk.Frame(content, bg=self.colors["bg"])
        dashboard.pack(fill=tk.X, padx=18, pady=12)

        self.lat_label = self._stat_card(dashboard, "纬度 Latitude")
        self.lon_label = self._stat_card(dashboard, "经度 Longitude")
        self.epc_label = self._stat_card(dashboard, "EPC")
        self.rssi_label = self._stat_card(dashboard, "RSSI 值 (dBm)")

        status_frame = tk.Frame(content, bg=self.colors["bg"])
        status_frame.pack(fill=tk.X, padx=18, pady=6)
        self.status_label = ttk.Label(status_frame, text="", style="Status.TLabel", anchor="center")
        self.status_label.pack(fill=tk.X)

        buttons = tk.Frame(content, bg=self.colors["bg"])
        buttons.pack(fill=tk.X, padx=18, pady=6)
        self.btn_connect = ttk.Button(buttons, text="开始连接", command=self.on_connect, style="Primary.TButton")
        self.btn_disconnect = ttk.Button(buttons, text="断开连接", command=self.on_disconnect, style="Danger.TButton")
        self.btn_start = ttk.Button(buttons, text="开始盘存", command=self.on_start_inventory, style="Primary.TButton")
        self.btn_stop = ttk.Button(buttons, text="停止盘存", command=self.on_stop_inventory, style="Primary.TButton")
        for btn in (self.btn_connect, self.btn_disconnect, self.btn_start, self.btn_stop):
            btn.pack(side=tk.LEFT, padx=6)

        table_card = tk.Frame(content, bg=self.colors["card"], bd=1, relief=tk.SOLID)
        table_card.pack(fill=tk.BOTH, expand=True, padx=18, pady=12)

        table_frame = tk.Frame(table_card, bg=self.colors["card"])
        table_frame.pack(fill=tk.BOTH, expand=True, padx=8, pady=8)

        columns = ("idx", "epc", "count", "rssi", "lon", "lat")
        self.tree = ttk.Treeview(table_frame, columns=columns, show="headings", style="Table.Treeview")
        self.tree.heading("idx", text="序号")
        self.tree.heading("epc", text="EPC")
        self.tree.heading("count", text="计数")
        self.tree.heading("rssi", text="RSSI值")
        self.tree.heading("lon", text="经度")
        self.tree.heading("lat", text="纬度")

        self.tree.column("idx", width=60, anchor=tk.CENTER)
        self.tree.column("epc", width=360, anchor=tk.W)
        self.tree.column("count", width=80, anchor=tk.CENTER)
        self.tree.column("rssi", width=100, anchor=tk.CENTER)
        self.tree.column("lon", width=160, anchor=tk.CENTER)
        self.tree.column("lat", width=160, anchor=tk.CENTER)

        scrollbar = ttk.Scrollbar(table_frame, orient=tk.VERTICAL, command=self.tree.yview)
        self.tree.configure(yscrollcommand=scrollbar.set)
        self.tree.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        scrollbar.pack(side=tk.RIGHT, fill=tk.Y)

    def _stat_card(self, parent, title):
        card = ttk.Frame(parent, style="Card.TFrame")
        card.pack(side=tk.LEFT, expand=True, fill=tk.BOTH, padx=6)
        tk.Label(card, text=title, font=("Microsoft YaHei", 10), bg=self.colors["card"]).pack(pady=(10, 2))
        value_label = tk.Label(
            card,
            text="N/A",
            font=("Microsoft YaHei", 14, "bold"),
            bg=self.colors["card"],
            fg=self.colors["primary"],
        )
        value_label.pack(pady=(2, 12))
        return value_label

    def _set_status(self, text, color):
        self.status_label.config(text=text, foreground=color)

    def _refresh_buttons(self):
        self.btn_connect.config(state=tk.DISABLED if connection_active else tk.NORMAL)
        self.btn_disconnect.config(state=tk.NORMAL if connection_active else tk.DISABLED)
        self.btn_start.config(state=tk.NORMAL if connection_active and not inventory_active else tk.DISABLED)
        self.btn_stop.config(state=tk.NORMAL if inventory_active else tk.DISABLED)

    def _clear_ui(self):
        self.current_data = {"epc": "未开始盘存", "rssi": "未开始盘存", "lat": "N/A", "lon": "N/A"}
        self._update_current_labels()
        for item in self.tree.get_children():
            self.tree.delete(item)
        self.epc_row_map.clear()
        self.epc_count_map.clear()
        self.row_counter = 0

    def _update_current_labels(self):
        self.lat_label.config(text=self.current_data["lat"])
        self.lon_label.config(text=self.current_data["lon"])
        self.epc_label.config(text=self.current_data["epc"])
        self.rssi_label.config(text=self.current_data["rssi"])

    def on_connect(self):
        global connection_active, inventory_active
        connection_active = True
        inventory_active = False
        self._clear_ui()
        self._set_status("当前状态：已连接（未盘存）", "#27ae60")
        self._refresh_buttons()

    def on_disconnect(self):
        global connection_active, inventory_active
        connection_active = False
        inventory_active = False
        self._clear_ui()
        self._set_status("当前状态：未连接", "#e74c3c")
        self._refresh_buttons()

    def on_start_inventory(self):
        global inventory_active
        if not connection_active:
            return
        inventory_active = True
        self._set_status("当前状态：盘存中...", "#f39c12")
        self._refresh_buttons()

    def on_stop_inventory(self):
        global inventory_active
        inventory_active = False
        self._clear_ui()
        if connection_active:
            self._set_status("当前状态：已连接（未盘存）", "#27ae60")
        else:
            self._set_status("当前状态：未连接", "#e74c3c")
        self._refresh_buttons()

    def _poll_queue(self):
        while not self.out_queue.empty():
            data = self.out_queue.get()
            self._handle_data(data)
        self.root.after(100, self._poll_queue)

    def _handle_data(self, data):
        if not (connection_active and inventory_active):
            return
        epc = data.get("epc")
        rssi = data.get("rssi")
        lon_val = data.get("lon", "N/A")
        lat_val = data.get("lat", "N/A")

        if epc:
            self.current_data.update({"epc": epc, "rssi": rssi, "lon": lon_val, "lat": lat_val})
            self._update_current_labels()
            self._update_table(epc, rssi, lon_val, lat_val)

    def _update_table(self, epc, rssi, lon_val, lat_val):
        if epc not in self.epc_count_map:
            self.epc_count_map[epc] = 1
        else:
            self.epc_count_map[epc] += 1

        if epc in self.epc_row_map:
            item_id = self.epc_row_map[epc]
            self.tree.item(
                item_id,
                values=(
                    self.tree.item(item_id, "values")[0],
                    epc,
                    self.epc_count_map[epc],
                    rssi,
                    lon_val,
                    lat_val,
                ),
            )
        else:
            self.row_counter += 1
            item_id = self.tree.insert(
                "",
                tk.END,
                values=(self.row_counter, epc, self.epc_count_map[epc], rssi, lon_val, lat_val),
            )
            self.epc_row_map[epc] = item_id


def main():
    ser = open_gps_serial(GPS_SERIAL_PORT, GPS_BAUDRATE)

    gps_thread = threading.Thread(target=gps_loop, args=(ser,), daemon=True)
    gps_thread.start()

    out_queue = queue.Queue()
    data_thread = threading.Thread(target=send_data_loop, args=(out_queue,), daemon=True)
    data_thread.start()

    root = tk.Tk()
    app = RFIDApp(root, out_queue)
    root.mainloop()


if __name__ == "__main__":
    main()
