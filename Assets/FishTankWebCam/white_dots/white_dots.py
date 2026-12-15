import os
import random
import numpy as np
import torch
import torch.nn as nn
import torch.optim as optim
from torch.utils.data import Dataset, DataLoader
from torchvision import transforms
from PIL import Image, ImageDraw, ImageFilter
from tqdm import tqdm

# ==========================================
# 1. Synthetic Dataset Generator
# ==========================================
class DotDataset(Dataset):
    """
    Generates 512x512 RGB images with a dark noisy background and 
    a random number of white/light dots (0 to max_dots).
    Replace __getitem__ with file loading if using your own PNGs + CSV labels.
    """
    def __init__(self, num_samples=2000, img_size=512, max_dots=50):
        self.num_samples = num_samples
        self.img_size = img_size
        self.max_dots = max_dots
        self.to_tensor = transforms.ToTensor()

    def __len__(self):
        return self.num_samples

    def __getitem__(self, idx):
        # Create dark background with slight color variation (RGB)
        bg_val = random.randint(5, 35)
        bg_color = (
            bg_val + random.randint(-5, 5),
            bg_val + random.randint(-5, 5),
            bg_val + random.randint(-5, 10)
        )
        img = Image.new("RGB", (self.img_size, self.img_size), bg_color)
        draw = ImageDraw.Draw(img)

        num_dots = random.randint(0, self.max_dots)

        for _ in range(num_dots):
            x = random.randint(10, self.img_size - 10)
            y = random.randint(10, self.img_size - 10)
            radius = random.uniform(1.5, 5.0)
            
            # White/light intensity (significantly brighter than background)
            brightness = random.randint(180, 255)
            dot_color = (
                brightness,
                brightness - random.randint(0, 15),
                brightness - random.randint(0, 15)
            )
            draw.ellipse([x - radius, y - radius, x + radius, y + radius], fill=dot_color)

        # Slight Gaussian blur to simulate anti-aliasing / sensor bloom
        if random.random() > 0.3:
            img = img.filter(ImageFilter.GaussianBlur(radius=random.uniform(0.3, 1.0)))

        # Convert to Tensor [3, 512, 512] normalized to [0.0, 1.0]
        tensor_img = self.to_tensor(img)

        # Add subtle sensor noise
        noise = torch.randn_like(tensor_img) * 0.02
        tensor_img = torch.clamp(tensor_img + noise, 0.0, 1.0)

        label = torch.tensor([float(num_dots)], dtype=torch.float32)
        return tensor_img, label


# ==========================================
# 2. Lightweight Counting CNN Architecture
# ==========================================
class DotCounterCNN(nn.Module):
    def __init__(self):
        super().__init__()
        # Downsample spatial dimensions while extracting dot features
        self.features = nn.Sequential(
            # Input: [B, 3, 512, 512]
            nn.Conv2d(3, 16, kernel_size=3, stride=2, padding=1), # -> 256x256
            nn.BatchNorm2d(16),
            nn.ReLU(inplace=True),

            nn.Conv2d(16, 32, kernel_size=3, stride=2, padding=1), # -> 128x128
            nn.BatchNorm2d(32),
            nn.ReLU(inplace=True),

            nn.Conv2d(32, 64, kernel_size=3, stride=2, padding=1), # -> 64x64
            nn.BatchNorm2d(64),
            nn.ReLU(inplace=True),

            nn.Conv2d(64, 128, kernel_size=3, stride=2, padding=1), # -> 32x32
            nn.BatchNorm2d(128),
            nn.ReLU(inplace=True),
            
            nn.Conv2d(128, 128, kernel_size=3, stride=1, padding=1), # -> 32x32
            nn.ReLU(inplace=True),
        )
        
        # Global Average Pooling preserves spatial density information
        self.pool = nn.AdaptiveAvgPool2d((1, 1))
        
        self.regressor = nn.Sequential(
            nn.Flatten(),
            nn.Linear(128, 64),
            nn.ReLU(inplace=True),
            nn.Linear(64, 1) # Outputs continuous dot count
        )

    def forward(self, x):
        x = self.features(x)
        x = self.pool(x)
        x = self.regressor(x)
        return x


# ==========================================
# 3. Training Loop with Progress Tracking
# ==========================================
def train_model():
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"Training on device: {device}")

    train_dataset = DotDataset(num_samples=2000, max_dots=50)
    val_dataset = DotDataset(num_samples=300, max_dots=50)

    train_loader = DataLoader(train_dataset, batch_size=32, shuffle=True, num_workers=2)
    val_loader = DataLoader(val_dataset, batch_size=32, shuffle=False, num_workers=2)

    model = DotCounterCNN().to(device)
    criterion = nn.SmoothL1Loss()  # Huber loss is robust to count outliers
    optimizer = optim.AdamW(model.parameters(), lr=1e-3, weight_decay=1e-4)
    scheduler = optim.lr_scheduler.ReduceLROnPlateau(optimizer, mode='min', patience=2, factor=0.5)

    epochs = 15

    for epoch in range(1, epochs + 1):
        model.train()
        running_loss = 0.0
        
        # Live progress bar per epoch
        pbar = tqdm(train_loader, desc=f"Epoch {epoch:02d}/{epochs:02d} [Train]", unit="batch")
        for images, targets in pbar:
            images, targets = images.to(device), targets.to(device)

            optimizer.zero_grad()
            outputs = model(images)
            loss = criterion(outputs, targets)
            loss.backward()
            optimizer.step()

            running_loss += loss.item() * images.size(0)
            pbar.set_postfix({"loss": f"{loss.item():.4f}"})

        train_loss = running_loss / len(train_dataset)

        # Validation phase
        model.eval()
        val_loss = 0.0
        mae_total = 0.0
        with torch.no_grad():
            for images, targets in val_loader:
                images, targets = images.to(device), targets.to(device)
                outputs = model(images)
                loss = criterion(outputs, targets)
                val_loss += loss.item() * images.size(0)
                mae_total += torch.abs(outputs - targets).sum().item()

        val_loss /= len(val_dataset)
        val_mae = mae_total / len(val_dataset) # Mean Absolute Error in dot count
        scheduler.step(val_loss)

        print(f"--> Summary Epoch {epoch:02d}: Train Loss: {train_loss:.4f} | Val Loss: {val_loss:.4f} | Avg Count Error (MAE): ±{val_mae:.2f} dots\n")

    return model


# ==========================================
# 4. Export to ONNX
# ==========================================
def export_to_onnx(model, filename="white_dots.onnx"):
    model.eval()
    model.cpu()

    # Dummy input matching [Batch, Channels, Height, Width]
    dummy_input = torch.randn(1, 3, 512, 512, requires_grad=False)

    torch.onnx.export(
        model,
        dummy_input,
        filename,
        export_params=True,
        opset_version=15,          # Broadly compatible with Unity Sentis / Barracuda / ONNX Runtime
        do_constant_folding=True,
        input_names=["input_image"],
        output_names=["dot_count"],
        dynamic_axes={
            "input_image": {0: "batch_size"},
            "dot_count": {0: "batch_size"}
        }
    )
    print(f"Successfully exported model to {os.path.abspath(filename)}")


if __name__ == "__main__":
    trained_model = train_model()
    export_to_onnx(trained_model, "dot_counter.onnx")
