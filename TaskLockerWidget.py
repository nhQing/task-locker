import customtkinter as ctk
import win32gui
import win32process
import psutil
import os

# Cấu hình giao diện tối giản, luôn nổi trên cùng
ctk.set_appearance_mode("dark")
ctk.set_default_color_theme("blue")

class TaskLockerWidget(ctk.CTk):
    def __init__(self):
        super().__init__()
        self.title("Task Locker")
        self.geometry("300x420")
        self.attributes("-topmost", True)  # Luôn nổi như Widget
        
        self.locked_apps = {"chrome.exe", "msedge.exe"}  # Mặc định khóa trình duyệt
        self.system_whitelist = {"explorer.exe", "ApplicationFrameHost.exe", "TextInputHost.exe", os.path.basename(__file__)}
        self.checkboxes = {}

        # Tiêu đề & Nút làm mới
        header = ctk.CTkFrame(self, fg_color="transparent")
        header.pack(fill="x", padx=10, pady=(10, 5))
        
        ctk.CTkLabel(header, text="Khóa ứng dụng giữ lại", font=("Segoe UI", 14, "bold")).pack(side="left")
        ctk.CTkButton(header, text="↻", width=30, command=self.refresh_apps).pack(side="right")

        # Danh sách ứng dụng đang mở
        self.scroll_frame = ctk.CTkScrollableFrame(self, height=280)
        self.scroll_frame.pack(fill="both", expand=True, padx=10, pady=5)

        # Nút Đóng tất cả (giống nút X trên Android)
        self.clean_btn = ctk.CTkButton(
            self, text="✖ Đóng tất cả app chưa khóa", 
            fg_color="#d9534f", hover_color="#c9302c",
            height=40, font=("Segoe UI", 13, "bold"),
            command=self.close_unlocked_apps
        )
        self.clean_btn.pack(fill="x", padx=10, pady=10)

        self.refresh_apps()

    def get_open_apps(self):
        apps = {}
        current_pid = os.getpid()

        def enum_handler(hwnd, _):
            if win32gui.IsWindowVisible(hwnd) and win32gui.GetWindowText(hwnd):
                _, pid = win32process.GetWindowThreadProcessId(hwnd)
                if pid != current_pid:
                    try:
                        proc = psutil.Process(pid)
                        exe_name = proc.name()
                        if exe_name not in self.system_whitelist:
                            apps[exe_name] = win32gui.GetWindowText(hwnd)
                    except (psutil.NoSuchProcess, psutil.AccessDenied):
                        pass

        win32gui.EnumWindows(enum_handler, None)
        return apps

    def refresh_apps(self):
        for widget in self.scroll_frame.winfo_children():
            widget.destroy()
        self.checkboxes.clear()

        apps = self.get_open_apps()
        for exe_name, title in apps.items():
            var = ctk.BooleanVar(value=(exe_name in self.locked_apps))
            cb = ctk.CTkCheckBox(
                self.scroll_frame, 
                text=f"🔒 {exe_name}", 
                variable=var,
                command=lambda e=exe_name, v=var: self.toggle_lock(e, v)
            )
            cb.pack(anchor="w", pady=4, padx=5)
            self.checkboxes[exe_name] = var

    def toggle_lock(self, exe_name, var):
        if var.get():
            self.locked_apps.add(exe_name)
        else:
            self.locked_apps.discard(exe_name)

    def close_unlocked_apps(self):
        apps = self.get_open_apps()
        for exe_name in apps:
            if exe_name not in self.locked_apps:
                for proc in psutil.process_iter(['name']):
                    if proc.info['name'] == exe_name:
                        try:
                            proc.terminate()  # Đóng ứng dụng
                        except (psutil.NoSuchProcess, psutil.AccessDenied):
                            pass
        self.after(500, self.refresh_apps)

if __name__ == "__main__":
    app = TaskLockerWidget()
    app.mainloop()
